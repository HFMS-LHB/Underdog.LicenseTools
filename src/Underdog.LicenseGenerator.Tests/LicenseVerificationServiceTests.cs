using System.Text.Json;
using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseSigning;
using Xunit;

namespace Underdog.LicenseGenerator.Tests;

public sealed class LicenseVerificationServiceTests
{
    private static string MakeMachineCode(Dictionary<string, string> components, int required = 2)
    {
        var machine = new LicenseMachineInfo
        {
            RequiredMatchCount = required,
            Components = components
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(machine);
        var b64Url = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return "UGM3." + b64Url;
    }

    [Fact]
    public void ReverseParse_AutoMatchesSavedKeyAndRestoresAllBatchMachineCodes()
    {
        var (pub1, priv1) = LicenseSigner.GenerateKeyPair();
        var (pub2, priv2) = LicenseSigner.GenerateKeyPair();
        var savedKeys = new[]
        {
            new KeyRecord { Name = "KeyA", PrivateKey = priv1, PublicKey = pub1, PublicKeyFingerprint = RsaKeyValidator.ComputePublicKeyFingerprint(pub1) },
            new KeyRecord { Name = "KeyB", PrivateKey = priv2, PublicKey = pub2, PublicKeyFingerprint = RsaKeyValidator.ComputePublicKeyFingerprint(pub2) }
        };

        var code1 = MakeMachineCode(new() { ["UUID"] = "U1", ["CPU"] = "C1", ["BIOS"] = "B1" });
        var code2 = MakeMachineCode(new() { ["UUID"] = "U2", ["CPU"] = "C2", ["BIOS"] = "B2" });

        var now = DateTimeOffset.UtcNow;
        var token1 = LicenseSigner.IssueLicense(new LicenseIssueRequest
        {
            MachineCode = code1,
            Product = "DemoProd",
            Scope = LicenseScopes.Device,
            Type = LicenseTypes.Official,
            StartTime = now.AddDays(-1),
            EndTime = now.AddDays(30),
            Customer = "测试客户",
            Claims = new() { ["oemCode"] = "dealer-a" }
        }, priv2);

        var token2 = LicenseSigner.IssueLicense(new LicenseIssueRequest
        {
            MachineCode = code2,
            Product = "DemoProd",
            Scope = LicenseScopes.Device,
            Type = LicenseTypes.Official,
            StartTime = now.AddDays(-1),
            EndTime = now.AddDays(30),
            Customer = "测试客户"
        }, priv2);

        var parsed = LicenseVerificationService.ReverseParse(token1 + "\n" + token2, activePublicKeyPem: null, savedKeys);

        Assert.True(parsed.Success);
        Assert.True(parsed.SignatureVerified);
        Assert.Equal("KeyB", parsed.MatchedKey?.Name);
        Assert.Equal(2, parsed.TokenCount);
        Assert.Equal(2, parsed.ReconstructedMachineCodes.Count);
        Assert.Equal("DemoProd", parsed.PrimaryPayload?.Product);
        Assert.Equal("dealer-a", parsed.PrimaryPayload?.GetClaim("oemCode"));
    }

    [Fact]
    public void VerifyDetailed_AutoMatchesKey_ChecksProductScopeAndHardwareMatch()
    {
        var (pub, priv) = LicenseSigner.GenerateKeyPair();
        var savedKeys = new[]
        {
            new KeyRecord { Name = "MainKey", PrivateKey = priv, PublicKey = pub, PublicKeyFingerprint = RsaKeyValidator.ComputePublicKeyFingerprint(pub) }
        };

        var machineMatch = MakeMachineCode(new() { ["UUID"] = "U1", ["CPU"] = "C1", ["BIOS"] = "B1" });
        var machineMismatch = MakeMachineCode(new() { ["UUID"] = "X9", ["CPU"] = "Y9", ["BIOS"] = "Z9" });
        var now = DateTimeOffset.UtcNow;

        var token = LicenseSigner.IssueLicense(new LicenseIssueRequest
        {
            MachineCode = machineMatch,
            Product = "DemoProd",
            Scope = LicenseScopes.Device,
            Type = LicenseTypes.Official,
            StartTime = now.AddDays(-1),
            EndTime = now.AddDays(30),
        }, priv);

        // 1. 不显式传公钥：自动匹配密钥库 + 产品/范围 + 硬件匹配全部通过
        var ok = LicenseVerificationService.VerifyDetailed(
            token,
            explicitPublicKeyPem: null,
            savedKeys,
            expectedProduct: "DemoProd",
            expectedScope: LicenseScopes.Device,
            targetMachineCodesText: "CAB-01," + machineMatch);

        Assert.True(ok.AllPassed);
        Assert.True(ok.UsedAutoMatchedKey);
        Assert.Equal("MainKey", ok.ResolvedKeyName);
        Assert.Contains("硬件匹配：✓ 通过", ok.ReportText);

        // 2. 目标机器码硬件不匹配：报告明确失败
        var badHw = LicenseVerificationService.VerifyDetailed(
            token,
            explicitPublicKeyPem: pub,
            savedKeys,
            expectedProduct: "DemoProd",
            expectedScope: LicenseScopes.Device,
            targetMachineCodesText: machineMismatch);

        Assert.False(badHw.AllPassed);
        Assert.Contains("硬件匹配：✗ 不匹配", badHw.ReportText);

        // 3. 预期 Product 不一致：校验不通过
        var badProd = LicenseVerificationService.VerifyDetailed(
            token,
            explicitPublicKeyPem: pub,
            savedKeys,
            expectedProduct: "OtherProd",
            expectedScope: LicenseScopes.Device,
            targetMachineCodesText: machineMatch);

        Assert.False(badProd.AllPassed);
    }
}
