using Underdog.LicenseClient;

namespace Underdog.LicenseGenerator.Core.Models;

/// <summary>
/// 产品方案中单个场景允许的授权类型策略。
/// </summary>
public static class LicenseTypePolicies
{
    public const string AllowAny = "any";
    public const string OfficialOnly = "official_only";
    public const string TrialOnly = "trial_only";
}

/// <summary>
/// 单个 Scope（standalone / server / device）下的默认签发参数与 Claims 字段定义。
/// </summary>
public sealed class ScopePreset
{
    public string DefaultLicenseType { get; set; } = LicenseTypes.Official;

    /// <summary>
    /// 授权类型约束策略：any（不限）/ official_only（仅限正式）/ trial_only（仅限试用）。
    /// 旧数据缺失此字段时默认为 any，100% 向后兼容。
    /// </summary>
    public string LicenseTypePolicy { get; set; } = LicenseTypePolicies.AllowAny;

    public int DefaultWarnDays { get; set; } = 15;

    public List<ClaimFieldSchema> Claims { get; set; } = new();

    public bool AllowsOfficial()
        => !string.Equals(LicenseTypePolicy, LicenseTypePolicies.TrialOnly, StringComparison.OrdinalIgnoreCase);

    public bool AllowsTrial()
        => !string.Equals(LicenseTypePolicy, LicenseTypePolicies.OfficialOnly, StringComparison.OrdinalIgnoreCase);

    public bool IsLicenseTypeLocked() => !AllowsOfficial() || !AllowsTrial();

    public string GetEffectiveDefaultLicenseType()
    {
        if (string.Equals(LicenseTypePolicy, LicenseTypePolicies.OfficialOnly, StringComparison.OrdinalIgnoreCase))
        {
            return LicenseTypes.Official;
        }

        if (string.Equals(LicenseTypePolicy, LicenseTypePolicies.TrialOnly, StringComparison.OrdinalIgnoreCase))
        {
            return LicenseTypes.Trial;
        }

        return string.IsNullOrWhiteSpace(DefaultLicenseType) ? LicenseTypes.Official : DefaultLicenseType;
    }
}

/// <summary>
/// 批量导入 CSV/Excel 表格时的列映射预设，可随产品方案持久化复用。
/// </summary>
public sealed class ImportMappingPreset
{
    public string Name { get; set; } = string.Empty;

    public string Scope { get; set; } = LicenseScopes.Device;

    public string MachineCodeColumn { get; set; } = string.Empty;

    public string? TargetLabelColumn { get; set; }

    /// <summary>Claim Key -> 表格列名映射。</summary>
    public Dictionary<string, string> ClaimColumns { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IgnoreReservedClaimValues { get; set; } = true;
}

/// <summary>
/// 通用产品方案档案：绑定 ProductCode、默认签发密钥、各 Scope 的 Claims Schema 与导入列映射。
/// </summary>
public sealed class ProductProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public string ProductCode { get; set; } = string.Empty;

    public Guid? DefaultKeyId { get; set; }

    public Dictionary<string, ScopePreset> ScopePresets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<ImportMappingPreset> ImportMappings { get; set; } = new();

    public string Notes { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool IsDeleted { get; set; }
}
