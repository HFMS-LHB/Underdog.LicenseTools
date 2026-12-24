using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Xunit;

namespace Underdog.LicenseGenerator.Tests;

public sealed class ClaimsSchemaEngineTests
{
    private static ScopePreset BuildServerPreset() => new()
    {
        Claims =
        [
            new ClaimFieldSchema
            {
                Key = "maxDevices",
                Label = "最大设备数",
                ValueType = ClaimValueType.Integer,
                MinValue = 0,
                DefaultValue = "0",
                IsRequired = false
            }
        ]
    };

    private static ScopePreset BuildDevicePreset() => new()
    {
        Claims =
        [
            new ClaimFieldSchema
            {
                Key = "oemCode",
                Label = "OEM 渠道",
                ValueType = ClaimValueType.Slug,
                MaxLength = 64,
                ReservedValues = ["universal", "default"],
                IsRequired = false
            },
            new ClaimFieldSchema
            {
                Key = "deviceModel",
                Label = "柜型编码",
                ValueType = ClaimValueType.String,
                MaxLength = 64,
                IsRequired = false
            }
        ]
    };

    [Fact]
    public void MergeFourLayers_FiltersCustomerDefaultsByActiveScope_AndAppliesPriority()
    {
        var customerDefaults = new Dictionary<string, string>
        {
            ["oemCode"] = "dealer-alpha",
            ["maxDevices"] = "20"
        };

        // 签发 server 时：仅自动带出 maxDevices=20，不污染 oemCode
        var serverMerged = ClaimsSchemaEngine.MergeFourLayers(BuildServerPreset(), customerDefaults);
        Assert.Single(serverMerged);
        Assert.Equal("20", serverMerged["maxDevices"]);
        Assert.False(serverMerged.ContainsKey("oemCode"));

        // 签发 device 时：仅自动带出 oemCode=dealer-alpha，不污染 maxDevices，且行覆写与手动修改按优先级覆盖
        var rowOverride = new Dictionary<string, string> { ["deviceModel"] = "S200", ["oemCode"] = "dealer-beta" };
        var manual = new Dictionary<string, string> { ["deviceModel"] = "S300" };
        var deviceMerged = ClaimsSchemaEngine.MergeFourLayers(BuildDevicePreset(), customerDefaults, rowOverride, manual);

        Assert.Equal("dealer-beta", deviceMerged["oemCode"]);
        Assert.Equal("S300", deviceMerged["deviceModel"]);
        Assert.False(deviceMerged.ContainsKey("maxDevices"));
    }

    [Fact]
    public void ValidateAndBuild_EnforcesTypesSlugReservedValuesAndOmitsOptionalEmpty()
    {
        var devicePreset = BuildDevicePreset();

        // Slug 自动规整为小写，空可选字段自动省略
        var ok = ClaimsSchemaEngine.ValidateAndBuild(devicePreset,
        [
            new("oemCode", "  Dealer-Alpha  "),
            new("deviceModel", "")
        ]);
        Assert.True(ok.IsValid);
        Assert.Single(ok.Claims);
        Assert.Equal("dealer-alpha", ok.Claims["oemCode"]);

        // 保留字拦截
        var reserved = ClaimsSchemaEngine.ValidateAndBuild(devicePreset, [new("oemCode", "default")]);
        Assert.False(reserved.IsValid);
        Assert.Contains("保留值", reserved.Errors[0].Message);

        // 非法整数拦截
        var badInt = ClaimsSchemaEngine.ValidateAndBuild(BuildServerPreset(), [new("maxDevices", "abc")]);
        Assert.False(badInt.IsValid);
        Assert.Contains("必须为整数", badInt.Errors[0].Message);
    }

    [Fact]
    public void ParseRawClaimsStrict_BlocksMalformedAndDuplicateLines_InsteadOfSilentlyDropping()
    {
        var malformed = ClaimsSchemaEngine.ParseRawClaimsStrict("maxDevices=5\n\noemCode:dealer-a");
        Assert.False(malformed.IsValid);
        Assert.Equal(3, malformed.Errors[0].LineNumber);

        var duplicate = ClaimsSchemaEngine.ParseRawClaimsStrict("oemCode=a\nOemCode=b");
        Assert.False(duplicate.IsValid);
        Assert.Contains("重复", duplicate.Errors[0].Message);

        // 空值可选键不阻断且不写入 payload
        var withEmpty = ClaimsSchemaEngine.ParseRawClaimsStrict("model=\nmaxDevices=10");
        Assert.True(withEmpty.IsValid);
        Assert.Single(withEmpty.Claims);
        Assert.Equal("10", withEmpty.Claims["maxDevices"]);
    }
}
