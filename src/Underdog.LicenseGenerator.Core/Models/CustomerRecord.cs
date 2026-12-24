namespace Underdog.LicenseGenerator.Core.Models;

/// <summary>
/// 客户/经销商档案，保存客户标识信息及客户级默认 Claims（如 OEM 渠道标识、默认配额等）。
/// </summary>
public sealed class CustomerRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public string Contact { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    public Dictionary<string, string> DefaultClaims { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool IsDeleted { get; set; }
}
