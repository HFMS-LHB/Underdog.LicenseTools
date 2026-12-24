using System.Text.Json;
using MiniExcelLibs;
using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Xunit;

namespace Underdog.LicenseGenerator.Tests;

public sealed class WorkflowAlignmentTests
{
    private static string MakeMachineCode(string id)
    {
        var machine = new LicenseMachineInfo
        {
            RequiredMatchCount = 2,
            Components = new() { ["UUID"] = id, ["CPU"] = "C-" + id, ["BIOS"] = "B-" + id }
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(machine);
        var b64Url = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return "UGM3." + b64Url;
    }

    [Fact]
    public void ScopePreset_LicenseTypePolicy_EnforcesLocks_AndBackwardCompatibleWithLegacyJson()
    {
        var trialOnly = new ScopePreset
        {
            LicenseTypePolicy = LicenseTypePolicies.TrialOnly,
            DefaultLicenseType = LicenseTypes.Official // 即使误填正式，生效默认也规整为试用
        };
        Assert.False(trialOnly.AllowsOfficial());
        Assert.True(trialOnly.AllowsTrial());
        Assert.True(trialOnly.IsLicenseTypeLocked());
        Assert.Equal(LicenseTypes.Trial, trialOnly.GetEffectiveDefaultLicenseType());

        var officialOnly = new ScopePreset
        {
            LicenseTypePolicy = LicenseTypePolicies.OfficialOnly,
            DefaultLicenseType = LicenseTypes.Trial
        };
        Assert.True(officialOnly.AllowsOfficial());
        Assert.False(officialOnly.AllowsTrial());
        Assert.True(officialOnly.IsLicenseTypeLocked());
        Assert.Equal(LicenseTypes.Official, officialOnly.GetEffectiveDefaultLicenseType());

        // 旧版 JSON 不含 licenseTypePolicy 字段时默认回退 AllowAny（与仓储相同的 Web JSON 选项）
        var webOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var legacy = JsonSerializer.Deserialize<ScopePreset>(
            "{\"defaultLicenseType\":\"trial\",\"defaultWarnDays\":10,\"claims\":[]}",
            webOptions);
        Assert.NotNull(legacy);
        Assert.Equal(LicenseTypePolicies.AllowAny, legacy!.LicenseTypePolicy);
        Assert.False(legacy.IsLicenseTypeLocked());
        Assert.Equal(LicenseTypes.Trial, legacy.GetEffectiveDefaultLicenseType());
    }

    [Fact]
    public void ValidateProductProfile_RequiresAtLeastOneScopeWhenRequested_AndNormalizesPolicy()
    {
        var emptyScopeProfile = new ProductProfile
        {
            Name = "无场景方案",
            ProductCode = "NoScopeApp",
            ScopePresets = new Dictionary<string, ScopePreset>(StringComparer.OrdinalIgnoreCase)
        };

        var check = DirectoryValidators.ValidateProductProfile(
            emptyScopeProfile,
            Array.Empty<ProductProfile>(),
            requireAtLeastOneScope: true);
        Assert.False(check.IsValid);
        Assert.Contains("至少启用一个", check.Error);
    }

    [Fact]
    public void MergeFourLayers_WithEmptyScopePreset_DoesNotLeakUnrelatedCustomerClaims()
    {
        var emptyPreset = new ScopePreset { Claims = new List<ClaimFieldSchema>() };
        var customerDefaults = new Dictionary<string, string>
        {
            ["oemCode"] = "dealer-a",
            ["maxDevices"] = "10"
        };

        var merged = ClaimsSchemaEngine.MergeFourLayers(emptyPreset, customerDefaults);
        Assert.Empty(merged);
    }

    [Fact]
    public void TabularPreview_ValidatesPerRowClaims_ShowsEffectiveClaims_AndSkipRequiredUnblocksBaseForm()
    {
        var code1 = MakeMachineCode("DEV01");
        var code2 = MakeMachineCode("DEV02");
        var code3 = MakeMachineCode("DEV03");

        var rows = new List<Dictionary<string, object>>
        {
            new() { ["设备编号"] = "D-01", ["型号"] = "M200", ["渠道"] = "dealer-a", ["机器码"] = code1 },
            new() { ["设备编号"] = "D-02", ["型号"] = "", ["渠道"] = "dealer-a", ["机器码"] = code2 }, // 缺少必填型号
            new() { ["设备编号"] = "D-03", ["型号"] = "M300", ["渠道"] = "BAD UPPER!", ["机器码"] = code3 }, // 非法 Slug
        };

        using var ms = new MemoryStream();
        MiniExcel.SaveAs(ms, rows, sheetName: "Devices", excelType: ExcelType.XLSX);
        var table = TabularBatchImportService.ReadTable(ms.ToArray(), "test.xlsx");

        var scopePreset = new ScopePreset
        {
            Claims =
            [
                new ClaimFieldSchema { Key = "deviceModel", Label = "设备型号", ValueType = ClaimValueType.String, IsRequired = true },
                new ClaimFieldSchema { Key = "oemCode", Label = "渠道", ValueType = ClaimValueType.Slug, IsRequired = false }
            ]
        };

        // 公共表单中 deviceModel 留空，但已映射到表格列 → skipRequiredKeys 解除公共表单死锁
        var mappedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "deviceModel", "oemCode" };
        var baseFormCheck = ClaimsSchemaEngine.ValidateAndBuild(scopePreset, Array.Empty<KeyValuePair<string, string>>(), mappedKeys);
        Assert.True(baseFormCheck.IsValid);

        var mapping = new ImportMappingPreset
        {
            MachineCodeColumn = "机器码",
            TargetLabelColumn = "设备编号",
            ClaimColumns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["deviceModel"] = "型号",
                ["oemCode"] = "渠道"
            }
        };

        var preview = TabularBatchImportService.BuildPreviewRows(table, mapping, scopePreset, baseFormClaims: new Dictionary<string, string>());
        Assert.Equal(3, preview.Count);

        // 第 1 行就绪且 EffectiveClaims 完整
        Assert.Equal(TabularImportRowStatus.Ready, preview[0].Status);
        Assert.True(preview[0].IsSelectedByDefault);
        Assert.Equal("M200", preview[0].EffectiveClaims!["deviceModel"]);
        Assert.Equal("dealer-a", preview[0].EffectiveClaims!["oemCode"]);

        // 第 2 行缺必填参数 → 预览直接标为 InvalidClaims 且默认不选
        Assert.Equal(TabularImportRowStatus.InvalidClaims, preview[1].Status);
        Assert.False(preview[1].IsSelectedByDefault);

        // 第 3 行 Slug 格式错误 → 预览直接标为 InvalidClaims 且默认不选
        Assert.Equal(TabularImportRowStatus.InvalidClaims, preview[2].Status);
        Assert.False(preview[2].IsSelectedByDefault);
    }

    [Fact]
    public void RenewalBatchPlanner_RejectsMismatchedProductScopeOrPermanent_AndExtendsEachDeviceIndependently()
    {
        var today = new DateTime(2026, 6, 1);
        var code1 = MakeMachineCode("R01");
        var code2 = MakeMachineCode("R02");

        var rec1 = new IssuanceRecord
        {
            Id = Guid.NewGuid(),
            ProductCode = "AppA",
            Scope = LicenseScopes.Device,
            CustomerId = Guid.NewGuid(),
            CustomerName = "客户甲",
            TargetLabel = "DEV-01",
            MachineCode = code1,
            IsPermanent = false,
            StartTimeUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            EndTimeUtc = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero), // 未过期：还剩 1 个月
            Claims = new Dictionary<string, string> { ["oemCode"] = "alpha", ["deviceModel"] = "S100" }
        };

        var rec2 = new IssuanceRecord
        {
            Id = Guid.NewGuid(),
            ProductCode = "AppA",
            Scope = LicenseScopes.Device,
            CustomerId = Guid.NewGuid(),
            CustomerName = "客户乙",
            TargetLabel = "DEV-02",
            MachineCode = code2,
            IsPermanent = false,
            StartTimeUtc = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
            EndTimeUtc = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), // 已过期
            Claims = new Dictionary<string, string> { ["oemCode"] = "beta", ["deviceModel"] = "M500" }
        };

        // 跨产品拦截
        var wrongProd = new IssuanceRecord { ProductCode = "AppB", Scope = LicenseScopes.Device, MachineCode = code2, EndTimeUtc = rec1.EndTimeUtc };
        Assert.False(RenewalBatchPlanner.ValidateSelection([rec1, wrongProd]).IsValid);

        // 跨场景拦截
        var wrongScope = new IssuanceRecord { ProductCode = "AppA", Scope = LicenseScopes.Server, MachineCode = code2, EndTimeUtc = rec1.EndTimeUtc };
        Assert.False(RenewalBatchPlanner.ValidateSelection([rec1, wrongScope]).IsValid);

        // 含永久授权拦截
        var perm = new IssuanceRecord { ProductCode = "AppA", Scope = LicenseScopes.Device, MachineCode = code2, IsPermanent = true, EndTimeUtc = null };
        Assert.False(RenewalBatchPlanner.ValidateSelection([rec1, perm]).IsValid);

        // 同产品 + 同场景允许跨客户批量续期，且每台各自保留原客户、原参数与独立顺延日期
        Assert.True(RenewalBatchPlanner.ValidateSelection([rec1, rec2]).IsValid);
        var plans = RenewalBatchPlanner.BuildPlans([rec1, rec2], durationMonths: 12, today: today);
        Assert.Equal(2, plans.Count);

        // 设备 1：未过期，从原到期日 2026-07-01 顺延 12 个月到 2027-07-01，保留客户甲与 alpha/S100
        Assert.Equal("客户甲", plans[0].CustomerName);
        Assert.Equal("alpha", plans[0].OriginalClaims["oemCode"]);
        Assert.Equal("S100", plans[0].OriginalClaims["deviceModel"]);
        Assert.True(plans[0].IsExtendedFromPriorEnd);
        Assert.Equal(new DateTime(2027, 7, 1), plans[0].NewEndDate);
        Assert.True(plans[0].NewStartDate <= today);

        // 设备 2：已过期，从今日 2026-06-01 起算 12 个月到 2027-06-01，保留客户乙与 beta/M500
        Assert.Equal("客户乙", plans[1].CustomerName);
        Assert.Equal("beta", plans[1].OriginalClaims["oemCode"]);
        Assert.Equal("M500", plans[1].OriginalClaims["deviceModel"]);
        Assert.False(plans[1].IsExtendedFromPriorEnd);
        Assert.Equal(today, plans[1].NewStartDate);
        Assert.Equal(new DateTime(2027, 6, 1), plans[1].NewEndDate);
    }
}
