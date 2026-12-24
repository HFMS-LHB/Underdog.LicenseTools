using Underdog.LicenseClient;

namespace Underdog.LicenseGenerator.Core.Models;

/// <summary>
/// 单个 Scope（standalone / server / device）下的默认签发参数与 Claims 字段定义。
/// </summary>
public sealed class ScopePreset
{
    public string DefaultLicenseType { get; set; } = LicenseTypes.Official;

    public int DefaultWarnDays { get; set; } = 15;

    public List<ClaimFieldSchema> Claims { get; set; } = new();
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
