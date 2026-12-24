using System.Security.Cryptography;
using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Security;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseGenerator.Core.Storage;
using Underdog.LicenseSigning;
using Xunit;

namespace Underdog.LicenseGenerator.Tests;

public sealed class DirectoryStorageAndSerializerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly WorkspaceDatabase _db;
    private readonly AesGcmSecretProtector _protector;

    public DirectoryStorageAndSerializerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "underdog-dir-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _db = new WorkspaceDatabase(Path.Combine(_tempDir, "workspace.db"));
        _protector = new AesGcmSecretProtector(RandomNumberGenerator.GetBytes(32));
    }

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ProductProfileAndCustomerRepositories_CrudAndSoftDelete()
    {
        var (pub, priv) = LicenseSigner.GenerateKeyPair();
        var keyRepo = new SqliteKeyRepository(_db, _protector);
        var key = new KeyRecord { Name = "PassportKey", PrivateKey = priv, PublicKey = pub };
        await keyRepo.UpsertAsync(key);

        var profileRepo = new SqliteProductProfileRepository(_db);
        var profile = new ProductProfile
        {
            Name = "智能柜通用方案",
            ProductCode = "SmartCabinet",
            DefaultKeyId = key.Id,
            Notes = "测试方案",
            ScopePresets = new Dictionary<string, ScopePreset>(StringComparer.OrdinalIgnoreCase)
            {
                [LicenseScopes.Device] = new()
                {
                    DefaultLicenseType = LicenseTypes.Official,
                    DefaultWarnDays = 15,
                    Claims =
                    [
                        new ClaimFieldSchema
                        {
                            Key = "oemCode",
                            Label = "OEM 渠道",
                            ValueType = ClaimValueType.Slug,
                            ReservedValues = ["universal", "default"]
                        }
                    ]
                }
            }
        };

        await profileRepo.UpsertAsync(profile);
        var loadedProfiles = await profileRepo.LoadAllAsync();
        Assert.Single(loadedProfiles);
        Assert.Equal("SmartCabinet", loadedProfiles[0].ProductCode);
        Assert.Equal(key.Id, loadedProfiles[0].DefaultKeyId);
        Assert.Single(loadedProfiles[0].ScopePresets[LicenseScopes.Device].Claims);

        await profileRepo.SoftDeleteAsync(profile.Id);
        Assert.Empty(await profileRepo.LoadAllAsync(includeDeleted: false));
        Assert.Single(await profileRepo.LoadAllAsync(includeDeleted: true));

        var customerRepo = new SqliteCustomerRepository(_db);
        var customer = new CustomerRecord
        {
            Name = "星辰科技",
            Contact = "张工 13800000000",
            DefaultClaims = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["oemCode"] = "dealer-alpha",
                ["maxDevices"] = "20"
            }
        };

        await customerRepo.UpsertAsync(customer);
        var loadedCustomers = await customerRepo.LoadAllAsync();
        Assert.Single(loadedCustomers);
        Assert.Equal("dealer-alpha", loadedCustomers[0].DefaultClaims["oemCode"]);
        Assert.Equal("20", loadedCustomers[0].DefaultClaims["maxDevices"]);

        await customerRepo.SoftDeleteAsync(customer.Id);
        Assert.Empty(await customerRepo.LoadAllAsync());
    }

    [Fact]
    public void ProductProfileJson_ExportExcludesPrivateKey_AndImportAutoMatchesKeyByFingerprint()
    {
        var (pub, priv) = LicenseSigner.GenerateKeyPair();
        var fp = RsaKeyValidator.ComputePublicKeyFingerprint(pub);
        var key = new KeyRecord
        {
            Name = "ProdRSA",
            PrivateKey = priv,
            PublicKey = pub,
            PublicKeyFingerprint = fp
        };

        var original = new ProductProfile
        {
            Name = "标准硬件产品",
            ProductCode = "MyHardware",
            DefaultKeyId = key.Id,
            ScopePresets = new Dictionary<string, ScopePreset>(StringComparer.OrdinalIgnoreCase)
            {
                [LicenseScopes.Server] = new()
                {
                    DefaultLicenseType = LicenseTypes.Official,
                    DefaultWarnDays = 30,
                    Claims = [new ClaimFieldSchema { Key = "maxDevices", ValueType = ClaimValueType.Integer, MinValue = 0 }]
                }
            }
        };

        var json = DirectoryValidators.ExportProductProfileJson(original, [key]);
        Assert.DoesNotContain("BEGIN PRIVATE KEY", json);
        Assert.Contains(fp, json);

        // 导入到已有同名方案的环境：自动重命名并按指纹回绑本机密钥
        var imported = DirectoryValidators.ImportProductProfileJson(json, [original], [key]);
        Assert.True(imported.Success);
        Assert.NotNull(imported.Profile);
        Assert.Equal("标准硬件产品（导入）", imported.Profile!.Name);
        Assert.Equal(key.Id, imported.Profile.DefaultKeyId);
        Assert.Equal("ProdRSA", imported.MatchedKeyName);
    }
}
