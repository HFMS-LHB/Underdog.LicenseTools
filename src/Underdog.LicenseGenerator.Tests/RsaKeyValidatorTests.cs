using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseSigning;
using Xunit;

namespace Underdog.LicenseGenerator.Tests;

public sealed class RsaKeyValidatorTests
{
    [Fact]
    public void ValidKeyPair_PassesValidation_DerivesPublicKey_AndMatchesFingerprint()
    {
        var (pub, priv) = LicenseSigner.GenerateKeyPair();

        var privCheck = RsaKeyValidator.ValidatePrivateKeyPem(priv);
        var pubCheck = RsaKeyValidator.ValidatePublicKeyPem(pub);

        Assert.True(privCheck.IsValid);
        Assert.Equal(2048, privCheck.KeySizeBits);
        Assert.True(pubCheck.IsValid);
        Assert.Equal(2048, pubCheck.KeySizeBits);
        Assert.True(RsaKeyValidator.AreKeysPaired(priv, pub));

        var derivedPub = RsaKeyValidator.DerivePublicKeyPem(priv);
        Assert.True(RsaKeyValidator.AreKeysPaired(priv, derivedPub));

        var fpFromPub = RsaKeyValidator.ComputePublicKeyFingerprint(pub);
        var fpFromPriv = RsaKeyValidator.ComputePublicKeyFingerprint(priv);
        Assert.NotEmpty(fpFromPub);
        Assert.Equal(fpFromPub, fpFromPriv);
    }

    [Fact]
    public void ValidateKeyRecord_RejectsMismatchedPair_InvalidPem_AndDuplicateNames()
    {
        var (pub1, priv1) = LicenseSigner.GenerateKeyPair();
        var (pub2, _) = LicenseSigner.GenerateKeyPair();
        var existingId = Guid.NewGuid();
        var existing = new[]
        {
            new KeyRecord { Id = existingId, Name = "ProdKey", PrivateKey = priv1, PublicKey = pub1 }
        };

        // 名称重复（不区分大小写）
        var dupName = RsaKeyValidator.ValidateKeyRecord("prodkey", priv1, pub1, existing, editingId: null);
        Assert.False(dupName.IsValid);
        Assert.Contains("同名", dupName.Error);

        // 编辑自身允许保留原名
        var selfEdit = RsaKeyValidator.ValidateKeyRecord("prodkey", priv1, pub1, existing, editingId: existingId);
        Assert.True(selfEdit.IsValid);

        // 公私钥不配对
        var mismatch = RsaKeyValidator.ValidateKeyRecord("Key2", priv1, pub2, existing, editingId: null);
        Assert.False(mismatch.IsValid);
        Assert.Contains("不配对", mismatch.Error);

        // 私钥贴入公钥栏
        var wrongField = RsaKeyValidator.ValidateKeyRecord("Key3", "", priv1, existing, editingId: null);
        Assert.False(wrongField.IsValid);
        Assert.Contains("私钥文本", wrongField.Error);

        // 加密私钥提示明确
        var encPem = RsaKeyValidator.ValidatePrivateKeyPem("-----BEGIN ENCRYPTED PRIVATE KEY-----\nAAAA\n-----END ENCRYPTED PRIVATE KEY-----");
        Assert.False(encPem.IsValid);
        Assert.Contains("加密 PKCS#8", encPem.Error);
    }
}
