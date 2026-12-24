using System.Security.Cryptography;
using System.Text;

namespace Underdog.LicenseGenerator.Core.Security;

/// <summary>
/// 基于 AES-256-GCM 的跨平台本地机密保护器（Android Keystore 托管主密钥或单元测试均可复用）。
/// 密文格式：<c>{SchemePrefix}{Base64(12B Nonce | 16B Tag | Ciphertext)}</c>。
/// </summary>
public sealed class AesGcmSecretProtector : ISecretProtector
{
    private const int KeyBytes = 32;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    private readonly byte[] _masterKey;

    public AesGcmSecretProtector(byte[] masterKey, string schemePrefix = SecretProtectionPrefixes.CustomAesGcmV1)
    {
        ArgumentNullException.ThrowIfNull(masterKey);
        if (masterKey.Length != KeyBytes)
        {
            throw new ArgumentException($"AES-256-GCM 主密钥必须为 {KeyBytes} 字节。", nameof(masterKey));
        }

        if (string.IsNullOrWhiteSpace(schemePrefix) || !schemePrefix.EndsWith(':'))
        {
            throw new ArgumentException("密文前缀必须以冒号结尾。", nameof(schemePrefix));
        }

        _masterKey = (byte[])masterKey.Clone();
        SchemePrefix = schemePrefix;
    }

    public string SchemePrefix { get; }

    public bool IsProtected(string? storedValue)
        => !string.IsNullOrEmpty(storedValue) && storedValue.StartsWith(SchemePrefix, StringComparison.Ordinal);

    public string Protect(string? plaintext)
    {
        if (string.IsNullOrEmpty(plaintext))
        {
            return string.Empty;
        }

        if (IsProtected(plaintext))
        {
            return plaintext;
        }

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var tag = new byte[TagBytes];
        var cipher = new byte[plainBytes.Length];

        using (var aes = new AesGcm(_masterKey, TagBytes))
        {
            aes.Encrypt(nonce, plainBytes, cipher, tag);
        }

        var combined = new byte[NonceBytes + TagBytes + cipher.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, NonceBytes);
        Buffer.BlockCopy(tag, 0, combined, NonceBytes, TagBytes);
        Buffer.BlockCopy(cipher, 0, combined, NonceBytes + TagBytes, cipher.Length);

        return SchemePrefix + Convert.ToBase64String(combined);
    }

    public string Unprotect(string? storedValue)
    {
        if (string.IsNullOrEmpty(storedValue))
        {
            return string.Empty;
        }

        if (!storedValue.StartsWith(SchemePrefix, StringComparison.Ordinal))
        {
            if (SecretProtectionPrefixes.HasKnownProtectionPrefix(storedValue))
            {
                throw new CryptographicException($"存储机密使用了不兼容的加密方案前缀，当前期望 '{SchemePrefix}'。");
            }

            // 兼容旧版未加密明文，调用方可据 IsProtected == false 触发平滑重加密。
            return storedValue;
        }

        byte[] combined;
        try
        {
            combined = Convert.FromBase64String(storedValue[SchemePrefix.Length..]);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("本地加密数据 Base64 格式损坏。", ex);
        }

        if (combined.Length < NonceBytes + TagBytes)
        {
            throw new CryptographicException("本地加密数据长度非法。");
        }

        var nonce = combined.AsSpan(0, NonceBytes);
        var tag = combined.AsSpan(NonceBytes, TagBytes);
        var cipher = combined.AsSpan(NonceBytes + TagBytes);
        var plain = new byte[cipher.Length];

        using var aes = new AesGcm(_masterKey, TagBytes);
        aes.Decrypt(nonce, cipher, tag, plain);
        return Encoding.UTF8.GetString(plain);
    }
}

/// <summary>
/// 仅供非加密场景或纯存储单元测试使用的直通保护器。
/// </summary>
public sealed class PassthroughSecretProtector : ISecretProtector
{
    public string SchemePrefix => "plain:v0:";

    public bool IsProtected(string? storedValue) => false;

    public string Protect(string? plaintext) => plaintext ?? string.Empty;

    public string Unprotect(string? storedValue)
    {
        if (string.IsNullOrEmpty(storedValue))
        {
            return string.Empty;
        }

        if (SecretProtectionPrefixes.HasKnownProtectionPrefix(storedValue))
        {
            throw new CryptographicException("检测到受保护密文，直通保护器无法解密。");
        }

        return storedValue;
    }
}

/// <summary>
/// 基于 PBKDF2-HMAC-SHA256 + AES-256-GCM 的口令加密信封工具，供 WebDAV v2 加密备份复用。
/// </summary>
public static class PasswordEnvelopeCrypto
{
    public const string AlgorithmId = "PBKDF2-SHA256+AES-256-GCM";
    public const int DefaultIterations = 210_000;
    private const int SaltBytes = 16;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const int KeyBytes = 32;

    public sealed record EncryptedEnvelope(
        string Algorithm,
        int Iterations,
        string SaltBase64,
        string NonceBase64,
        string TagBase64,
        string CiphertextBase64);

    public static EncryptedEnvelope Encrypt(string plaintext, string passphrase, int iterations = DefaultIterations)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        if (string.IsNullOrEmpty(passphrase))
        {
            throw new ArgumentException("备份加密口令不能为空。", nameof(passphrase));
        }

        if (iterations < 10_000)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations), "PBKDF2 迭代次数不能低于 10,000。");
        }

        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var key = DeriveKey(passphrase, salt, iterations);

        try
        {
            var plainBytes = Encoding.UTF8.GetBytes(plaintext);
            var cipher = new byte[plainBytes.Length];
            var tag = new byte[TagBytes];

            using var aes = new AesGcm(key, TagBytes);
            aes.Encrypt(nonce, plainBytes, cipher, tag);

            return new EncryptedEnvelope(
                AlgorithmId,
                iterations,
                Convert.ToBase64String(salt),
                Convert.ToBase64String(nonce),
                Convert.ToBase64String(tag),
                Convert.ToBase64String(cipher));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static string Decrypt(EncryptedEnvelope envelope, string passphrase)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (!string.Equals(envelope.Algorithm, AlgorithmId, StringComparison.Ordinal))
        {
            throw new CryptographicException($"不支持的备份加密算法：{envelope.Algorithm}");
        }

        if (string.IsNullOrEmpty(passphrase))
        {
            throw new ArgumentException("请输入备份解密口令。", nameof(passphrase));
        }

        if (envelope.Iterations < 10_000)
        {
            throw new CryptographicException("备份信封迭代次数异常。");
        }

        var salt = Convert.FromBase64String(envelope.SaltBase64);
        var nonce = Convert.FromBase64String(envelope.NonceBase64);
        var tag = Convert.FromBase64String(envelope.TagBase64);
        var cipher = Convert.FromBase64String(envelope.CiphertextBase64);

        var key = DeriveKey(passphrase, salt, envelope.Iterations);
        try
        {
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] DeriveKey(string passphrase, byte[] salt, int iterations)
        => Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(passphrase),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            KeyBytes);
}
