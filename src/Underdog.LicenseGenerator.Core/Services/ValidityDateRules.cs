namespace Underdog.LicenseGenerator.Core.Services;

public sealed record ValidityDurationResult(
    DateTime StartDate,
    DateTime EndDate,
    bool IsExtendedFromPriorEnd,
    DateTime? PriorEndDate);

/// <summary>
/// 授权有效期与智能续期日期计算规则：
/// - 允许 <c>EndDate.Date >= StartDate.Date</c>（支持当天 1 天临时授权）；
/// - 未到期续期保持 <c>StartDate &lt;= Today</c>（避免提前导入触发 <c>NotStarted</c> 限权）并从原到期日顺延；
/// - 已过期续期从今天重新起算。
/// </summary>
public static class ValidityDateRules
{
    public static bool IsDateRangeValid(DateTime startDate, DateTime endDate, bool isPermanent)
        => isPermanent || endDate.Date >= startDate.Date;

    public static ValidityDurationResult ComputeDuration(
        DateTime currentStartDate,
        int months,
        DateTime? today = null,
        DateTime? renewalBaseEndDate = null)
    {
        if (months <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(months), "月数必须大于 0。");
        }

        var todayDate = (today ?? DateTime.Today).Date;

        if (renewalBaseEndDate.HasValue)
        {
            var oldEnd = renewalBaseEndDate.Value.Date;
            if (oldEnd >= todayDate)
            {
                // 未到期：起始日期不晚于今天（保留原起始日或今天），终止日从原到期日顺延。
                var safeStart = currentStartDate.Date <= todayDate ? currentStartDate.Date : todayDate;
                return new ValidityDurationResult(safeStart, oldEnd.AddMonths(months), true, oldEnd);
            }

            // 已过期：从今天重新起算。
            return new ValidityDurationResult(todayDate, todayDate.AddMonths(months), false, oldEnd);
        }

        var start = currentStartDate.Date < todayDate ? todayDate : currentStartDate.Date;
        return new ValidityDurationResult(start, start.AddMonths(months), false, null);
    }

    public static (DateTimeOffset StartUtc, DateTimeOffset? EndUtc) ToUtcBounds(
        DateTime startDate,
        DateTime endDate,
        bool isPermanent,
        TimeZoneInfo? localTimeZone = null)
    {
        var tz = localTimeZone ?? TimeZoneInfo.Local;
        var startLocal = DateTime.SpecifyKind(startDate.Date, DateTimeKind.Unspecified);
        var startUtc = new DateTimeOffset(startLocal, tz.GetUtcOffset(startLocal)).ToUniversalTime();

        if (isPermanent)
        {
            return (startUtc, null);
        }

        var endLocal = DateTime.SpecifyKind(endDate.Date.AddDays(1).AddSeconds(-1), DateTimeKind.Unspecified);
        var endUtc = new DateTimeOffset(endLocal, tz.GetUtcOffset(endLocal)).ToUniversalTime();
        return (startUtc, endUtc);
    }
}
