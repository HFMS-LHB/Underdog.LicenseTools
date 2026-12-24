using Underdog.LicenseClient;
using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Core.Services;

public sealed record RenewalBatchValidationResult(bool IsValid, string? Error = null);

/// <summary>
/// 批量续期中单台设备的独立上下文：各自保留原始客户、标签、专属参数与原到期日。
/// </summary>
public sealed class RenewalDevicePlan
{
    public required Guid SourceRecordId { get; init; }
    public required string TargetLabel { get; init; }
    public required string MachineCode { get; init; }
    public required string MachineHash { get; init; }
    public Guid? CustomerId { get; init; }
    public required string CustomerName { get; init; }
    public required Dictionary<string, string> OriginalClaims { get; init; }
    public DateTime? PriorStartDate { get; init; }
    public DateTime? PriorEndDate { get; init; }
    public DateTime NewStartDate { get; set; }
    public DateTime NewEndDate { get; set; }
    public bool IsExtendedFromPriorEnd { get; set; }
}

/// <summary>
/// 台账批量续期校验与独立顺延计算器：
/// - 强制约束同产品 + 同场景，拦截永久授权与空机器码；
/// - 为每台设备独立保留原始客户、标签、扩展参数及各自的原到期日顺延结果，杜绝首条覆写篡改。
/// </summary>
public static class RenewalBatchPlanner
{
    public static RenewalBatchValidationResult ValidateSelection(IReadOnlyList<IssuanceRecord> records)
    {
        if (records == null || records.Count == 0)
        {
            return new RenewalBatchValidationResult(false, "请先选择需要续期的设备");
        }

        var permanentCount = records.Count(r => r.IsPermanent || !r.EndTimeUtc.HasValue);
        if (permanentCount > 0)
        {
            return new RenewalBatchValidationResult(
                false,
                records.Count == 1
                    ? "该设备已是永久授权，无需续期"
                    : $"已含 {permanentCount} 台永久授权，请取消勾选后再续期");
        }

        if (records.Any(r => string.IsNullOrWhiteSpace(r.MachineCode)))
        {
            return new RenewalBatchValidationResult(false, "所选记录存在缺失机器码的设备，无法续期");
        }

        var firstProduct = (records[0].ProductCode ?? string.Empty).Trim();
        var firstScope = NormalizeScope(records[0].Scope);

        for (var i = 1; i < records.Count; i++)
        {
            var prod = (records[i].ProductCode ?? string.Empty).Trim();
            var scope = NormalizeScope(records[i].Scope);

            if (!string.Equals(prod, firstProduct, StringComparison.OrdinalIgnoreCase))
            {
                return new RenewalBatchValidationResult(false, "仅支持同一产品的设备批量续期");
            }

            if (!string.Equals(scope, firstScope, StringComparison.OrdinalIgnoreCase))
            {
                return new RenewalBatchValidationResult(false, "仅支持同一场景的设备批量续期");
            }
        }

        return new RenewalBatchValidationResult(true);
    }

    public static List<RenewalDevicePlan> BuildPlans(
        IReadOnlyList<IssuanceRecord> records,
        int durationMonths,
        DateTime? today = null)
    {
        var nowDate = (today ?? DateTime.Today).Date;
        var seenCodes = new HashSet<string>(StringComparer.Ordinal);
        var plans = new List<RenewalDevicePlan>(records.Count);

        foreach (var rec in records)
        {
            var code = (rec.MachineCode ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(code) || !seenCodes.Add(code))
            {
                continue;
            }

            var priorStart = rec.StartTimeUtc == default ? (DateTime?)null : rec.StartTimeUtc.ToLocalTime().Date;
            var priorEnd = rec.EndTimeUtc.HasValue ? rec.EndTimeUtc.Value.ToLocalTime().Date : (DateTime?)null;
            var range = ValidityDateRules.ComputeDuration(priorStart ?? nowDate, durationMonths, nowDate, priorEnd);

            plans.Add(new RenewalDevicePlan
            {
                SourceRecordId = rec.Id,
                TargetLabel = (rec.TargetLabel ?? string.Empty).Trim(),
                MachineCode = code,
                MachineHash = rec.MachineHash ?? string.Empty,
                CustomerId = rec.CustomerId,
                CustomerName = (rec.CustomerName ?? string.Empty).Trim(),
                OriginalClaims = new Dictionary<string, string>(
                    rec.Claims ?? new Dictionary<string, string>(),
                    StringComparer.OrdinalIgnoreCase),
                PriorStartDate = priorStart,
                PriorEndDate = priorEnd,
                NewStartDate = range.StartDate,
                NewEndDate = range.EndDate,
                IsExtendedFromPriorEnd = range.IsExtendedFromPriorEnd
            });
        }

        return plans;
    }

    public static void ApplyDurationExtension(
        IReadOnlyList<RenewalDevicePlan> plans,
        int durationMonths,
        DateTime? today = null)
    {
        var nowDate = (today ?? DateTime.Today).Date;
        foreach (var plan in plans)
        {
            var range = ValidityDateRules.ComputeDuration(
                plan.PriorStartDate ?? nowDate,
                durationMonths,
                nowDate,
                plan.PriorEndDate);
            plan.NewStartDate = range.StartDate;
            plan.NewEndDate = range.EndDate;
            plan.IsExtendedFromPriorEnd = range.IsExtendedFromPriorEnd;
        }
    }

    public static void ApplyFixedDateRange(
        IReadOnlyList<RenewalDevicePlan> plans,
        DateTime startDate,
        DateTime endDate)
    {
        foreach (var plan in plans)
        {
            plan.NewStartDate = startDate.Date;
            plan.NewEndDate = endDate.Date;
            plan.IsExtendedFromPriorEnd = false;
        }
    }

    private static string NormalizeScope(string? scope)
        => string.IsNullOrWhiteSpace(scope) ? LicenseScopes.Standalone : scope.Trim();
}
