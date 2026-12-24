using System.Security.Cryptography;
using Underdog.LicenseGenerator.Core.Security;
using Xunit;

namespace Underdog.LicenseGenerator.Tests;

public sealed class SecretProtectorTests
{
    [Fact]
    public void AesGcmSecretProtector_Roundtrip_AndRandomNonce()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var protector = new AesGcmSecretProtector(key, SecretProtectionPrefixes.AndroidKeystoreAesGcmV1);

        const string secret = "-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcw\n-----END PRIVATE KEY-----";
        var cipher1 = protector.Protect(secret);
        var cipher2 = protector.Protect(secret);

        Assert.True(protector.IsProtected(cipher1));
        Assert.StartsWith(SecretProtectionPrefixes.AndroidKeystoreAesGcmV1, cipher1);
        Assert.DoesNotContain("BEGIN PRIVATE KEY", cipher1);
        Assert.NotEqual(cipher1, cipher2); // 每次加密使用随机 Nonce
        Assert.Equal(secret, protector.Unprotect(cipher1));
        Assert.Equal(secret, protector.Unprotect(cipher2));
        Assert.Equal(cipher1, protector.Protect(cipher1)); // 已加密数据幂等不重复套壳
    }

    [Fact]
    public void AesGcmSecretProtector_LegacyPlaintextAndTamperChecks()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var protector = new AesGcmSecretProtector(key);

        // 旧版无前缀明文可读出，但 IsProtected 返回 false 便于触发重加密
        Assert.False(protector.IsProtected("legacy-plain-password"));
        Assert.Equal("legacy-plain-password", protector.Unprotect("legacy-plain-password"));

        // 异构加密前缀禁止当明文返回
        Assert.Throws<CryptographicException>(() => protector.Unprotect("dpapi:v1:AAAA"));

        // 篡改密文抛出 CryptographicException
        var cipher = protector.Protect("sensitive-value");
        var raw = Convert.FromBase64String(cipher[protector.SchemePrefix.Length..]);
        raw[^1] ^= 0xFF;
        var tampered = protector.SchemePrefix + Convert.ToBase64String(raw);
        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(tampered));
    }

    [Fact]
    public void PasswordEnvelopeCrypto_EncryptDecryptAndWrongPassword()
    {
        const string payload = """{"version":2,"keys":[{"name":"Prod"}]}""";
        var envelope = PasswordEnvelopeCrypto.Encrypt(payload, "StrongPass#2026", iterations: 20_000);

        Assert.Equal(PasswordEnvelopeCrypto.AlgorithmId, envelope.Algorithm);
        Assert.Equal(payload, PasswordEnvelopeCrypto.Decrypt(envelope, "StrongPass#2026"));

        Assert.ThrowsAny<CryptographicException>(() => PasswordEnvelopeCrypto.Decrypt(envelope, "WrongPass"));
    }
}
