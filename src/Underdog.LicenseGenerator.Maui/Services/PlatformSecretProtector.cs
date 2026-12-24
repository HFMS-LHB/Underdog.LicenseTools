using System.Security.Cryptography;
using System.Text;
using Underdog.LicenseGenerator.Core.Security;

namespace Underdog.LicenseGenerator.Maui.Services;

/// <summary>
/// 平台本地机密保护器工厂：Windows 走 DPAPI (CurrentUser)，Android 走 SecureStorage(Keystore) + AES-256-GCM。
/// </summary>
public static class PlatformSecretProtectorFactory
{
    public static ISecretProtector Create()
    {
#if WINDOWS
        return new WindowsDpapiSecretProtector();
#elif ANDROID
        return new AndroidKeystoreSecretProtector();
#else
        return new PassthroughSecretProtector();
#endif
    }
}

#if WINDOWS
/// <summary>
/// Windows 平台基于当前用户 DPAPI 的本地零打扰机密保护器。
/// </summary>
public sealed class WindowsDpapiSecretProtector : ISecretProtector
{
    public string SchemePrefix => SecretProtectionPrefixes.WindowsDpapiV1;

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
        var protectedBytes = ProtectedData.Protect(plainBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        return SchemePrefix + Convert.ToBase64String(protectedBytes);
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

            // 兼容旧版未加密明文。
            return storedValue;
        }

        byte[] protectedBytes;
        try
        {
            protectedBytes = Convert.FromBase64String(storedValue[SchemePrefix.Length..]);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("Windows DPAPI 密文 Base64 格式损坏。", ex);
        }

        var plainBytes = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(plainBytes);
    }
}
#endif

#if ANDROID
/// <summary>
/// Android 平台基于 SecureStorage (Android Keystore) 托管随机 256-bit 主密钥 + AES-256-GCM 的零打扰机密保护器。
/// </summary>
public sealed class AndroidKeystoreSecretProtector : ISecretProtector
{
    private const string StorageKeyName = "underdog_license_local_master_key_v1";

    private readonly SemaphoreSlim _initGate = new(1, 1);
    private volatile AesGcmSecretProtector? _inner;

    public string SchemePrefix => SecretProtectionPrefixes.AndroidKeystoreAesGcmV1;

    public async Task EnsureKeyReadyAsync(CancellationToken cancellationToken = default)
    {
        if (_inner != null)
        {
            return;
        }

        await _initGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_inner != null)
            {
                return;
            }

            var stored = await SecureStorage.Default.GetAsync(StorageKeyName).ConfigureAwait(false);
            byte[] masterKey;
            if (!string.IsNullOrWhiteSpace(stored))
            {
                masterKey = Convert.FromBase64String(stored);
                if (masterKey.Length != 32)
                {
                    throw new CryptographicException("Android Keystore 本地主密钥长度异常。");
                }
            }
            else
            {
                masterKey = RandomNumberGenerator.GetBytes(32);
                await SecureStorage.Default.SetAsync(StorageKeyName, Convert.ToBase64String(masterKey)).ConfigureAwait(false);
            }

            _inner = new AesGcmSecretProtector(masterKey, SchemePrefix);
        }
        finally
        {
            _initGate.Release();
        }
    }

    public bool IsProtected(string? storedValue)
        => !string.IsNullOrEmpty(storedValue) && storedValue.StartsWith(SchemePrefix, StringComparison.Ordinal);

    public string Protect(string? plaintext)
        => EnsureInner().Protect(plaintext);

    public string Unprotect(string? storedValue)
        => EnsureInner().Unprotect(storedValue);

    private AesGcmSecretProtector EnsureInner()
    {
        var current = _inner;
        if (current != null)
        {
            return current;
        }

        Task.Run(() => EnsureKeyReadyAsync()).GetAwaiter().GetResult();
        return _inner ?? throw new CryptographicException("无法初始化 Android Keystore 本地主密钥。");
    }
}
#endif
