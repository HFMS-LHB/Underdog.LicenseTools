namespace Underdog.LicenseGenerator.Core.Models;

/// <summary>
/// 批量签发批次头记录（单次签发可不建批次，批量签发归属同一 BatchId）。
/// </summary>
public sealed class IssuanceBatch
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? ProductProfileId { get; set; }

    public string ProductCode { get; set; } = string.Empty;

    public Guid? CustomerId { get; set; }

    public string CustomerName { get; set; } = string.Empty;

    public string Scope { get; set; } = string.Empty;

    public string LicenseType { get; set; } = string.Empty;

    public int ItemCount { get; set; }

    public string Note { get; set; } = string.Empty;

    public DateTimeOffset IssuedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool IsDeleted { get; set; }
}

/// <summary>
/// 单条签发台账明细。同时保存外键关联与历史文本快照，保证客户/方案修改后审计不失真。
/// </summary>
public sealed class IssuanceRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? BatchId { get; set; }

    /// <summary>对应 UGL3 Payload.LicenseId，全局唯一，用于跨端幂等合并。</summary>
    public string LicenseId { get; set; } = string.Empty;

    public Guid? ProductProfileId { get; set; }

    public string ProductCode { get; set; } = string.Empty;

    public Guid? CustomerId { get; set; }

    public string CustomerName { get; set; } = string.Empty;

    public Guid? KeyId { get; set; }

    public string KeyName { get; set; } = string.Empty;

    public string KeyFingerprint { get; set; } = string.Empty;

    public string Scope { get; set; } = string.Empty;

    public string LicenseType { get; set; } = string.Empty;

    public bool IsPermanent { get; set; }

    public DateTimeOffset IssuedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset StartTimeUtc { get; set; }

    public DateTimeOffset? EndTimeUtc { get; set; }

    public int WarnDays { get; set; } = 15;

    /// <summary>可选目标设备标签（如设备编号 CAB-001）。</summary>
    public string TargetLabel { get; set; } = string.Empty;

    public string MachineCode { get; set; } = string.Empty;

    /// <summary>规范化硬件组件指纹哈希，用于按设备聚合最新授权状态。</summary>
    public string MachineHash { get; set; } = string.Empty;

    public Dictionary<string, string> Claims { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string LicenseToken { get; set; } = string.Empty;

    public Guid? RenewedFromRecordId { get; set; }

    public string Notes { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool IsDeleted { get; set; }
}
