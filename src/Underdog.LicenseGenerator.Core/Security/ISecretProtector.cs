namespace Underdog.LicenseGenerator.Core.Security;

/// <summary>
/// 本地静态机密保护器（私钥、WebDAV 密码、云端备份口令）。
/// </summary>
public interface ISecretProtector
{
    /// <summary>密文版本前缀，例如 <c>dpapi:v1:</c> 或 <c>aesgcm-ks:v1:</c>。</summary>
    string SchemePrefix { get; }

    /// <summary>将明文加密为带版本前缀的字符串；空字符串返回空字符串。</summary>
    string Protect(string? plaintext);

    /// <summary>
    /// 解密带前缀的密文。
    /// 若输入无任何已知加密前缀，按旧版遗留明文原样返回，便于平滑迁移；
    /// 若前缀不匹配或密文损坏，抛出 <see cref="System.Security.Cryptography.CryptographicException"/>。
    /// </summary>
    string Unprotect(string? storedValue);

    /// <summary>判断存储值是否已经过受保护加密封装。</summary>
    bool IsProtected(string? storedValue);
}

public static class SecretProtectionPrefixes
{
    public const string WindowsDpapiV1 = "dpapi:v1:";
    public const string AndroidKeystoreAesGcmV1 = "aesgcm-ks:v1:";
    public const string CustomAesGcmV1 = "aesgcm:v1:";

    private static readonly string[] KnownPrefixes =
    {
        WindowsDpapiV1,
        AndroidKeystoreAesGcmV1,
        CustomAesGcmV1
    };

    public static bool HasKnownProtectionPrefix(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        foreach (var prefix in KnownPrefixes)
        {
            if (value.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
