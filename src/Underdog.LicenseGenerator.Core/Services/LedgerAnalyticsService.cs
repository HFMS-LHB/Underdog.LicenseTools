using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Services;

public enum LedgerExpiryState
{
    Permanent,
    Valid,
    ExpiringSoon,
    Expired
}

public sealed record DeviceLatestSnapshot(
    string DeviceGroupKey,
    IssuanceRecord LatestRecord,
    int HistoryCount,
    LedgerExpiryState ExpiryState,
    int? RemainingDays);

/// <summary>
/// 签发台账到期评估与“客户/设备最新授权状态”聚合引擎。
/// </summary>
public static class LedgerAnalyticsService
{
    public const int DefaultExpiringThresholdDays = 30;

    public static (LedgerExpiryState State, int? RemainingDays) EvaluateExpiry(
        IssuanceRecord record,
        DateTimeOffset nowUtc,
        int defaultExpiringDays = DefaultExpiringThresholdDays)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.IsPermanent || !record.EndTimeUtc.HasValue)
        {
            return (LedgerExpiryState.Permanent, null);
        }

        var endUtc = record.EndTimeUtc.Value;
        if (endUtc <= nowUtc)
        {
            var overdueDays = (int)Math.Floor((endUtc - nowUtc).TotalDays);
            return (LedgerExpiryState.Expired, Math.Min(0, overdueDays));
        }

        var remainingDays = (int)Math.Ceiling((endUtc - nowUtc).TotalDays);
        var threshold = Math.Max(record.WarnDays, Math.Max(0, defaultExpiringDays));
        return remainingDays <= threshold
            ? (LedgerExpiryState.ExpiringSoon, remainingDays)
            : (LedgerExpiryState.Valid, remainingDays);
    }

    /// <summary>
    /// 按 (客户, 产品标识, 机器指纹或设备标签) 聚合每台设备的最新一条有效签发记录。
    /// </summary>
    public static IReadOnlyList<DeviceLatestSnapshot> BuildLatestDeviceSnapshots(
        IEnumerable<IssuanceRecord> activeRecords,
        DateTimeOffset nowUtc,
        int defaultExpiringDays = DefaultExpiringThresholdDays)
    {
        var grouped = activeRecords
            .Where(r => !r.IsDeleted)
            .GroupBy(BuildDeviceGroupKey, StringComparer.OrdinalIgnoreCase);

        var snapshots = new List<DeviceLatestSnapshot>();
        foreach (var group in grouped)
        {
            var ordered = group
                .OrderByDescending(r => r.IssuedAtUtc)
                .ThenByDescending(r => r.CreatedAtUtc)
                .ToList();

            var latest = ordered[0];
            var (state, remaining) = EvaluateExpiry(latest, nowUtc, defaultExpiringDays);
            snapshots.Add(new DeviceLatestSnapshot(group.Key, latest, ordered.Count, state, remaining));
        }

        // 排序优先级：即将到期 → 已过期 → 有效（按到期早到晚）→ 永久
        return snapshots
            .OrderBy(s => s.ExpiryState switch
            {
                LedgerExpiryState.ExpiringSoon => 0,
                LedgerExpiryState.Expired => 1,
                LedgerExpiryState.Valid => 2,
                _ => 3
            })
            .ThenBy(s => s.LatestRecord.EndTimeUtc ?? DateTimeOffset.MaxValue)
            .ThenByDescending(s => s.LatestRecord.IssuedAtUtc)
            .ToList();
    }

    public static string BuildDeviceGroupKey(IssuanceRecord record)
    {
        var customerKey = record.CustomerId.HasValue
            ? record.CustomerId.Value.ToString("D")
            : "name:" + (record.CustomerName ?? string.Empty).Trim().ToLowerInvariant();
        var productKey = (record.ProductCode ?? string.Empty).Trim().ToLowerInvariant();
        var scopeKey = (record.Scope ?? string.Empty).Trim().ToLowerInvariant();
        var machineKey = !string.IsNullOrWhiteSpace(record.MachineHash)
            ? "hash:" + record.MachineHash.Trim()
            : (!string.IsNullOrWhiteSpace(record.TargetLabel)
                ? "label:" + record.TargetLabel.Trim().ToLowerInvariant()
                : "rec:" + record.Id.ToString("D"));

        return $"{customerKey}|{productKey}|{scopeKey}|{machineKey}";
    }
}
