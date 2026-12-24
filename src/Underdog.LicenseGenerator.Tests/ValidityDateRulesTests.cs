using Underdog.LicenseGenerator.Core.Services;
using Xunit;

namespace Underdog.LicenseGenerator.Tests;

public sealed class ValidityDateRulesTests
{
    [Fact]
    public void IsDateRangeValid_AllowsSameDayOneDayLicense()
    {
        var day = new DateTime(2026, 12, 24);
        Assert.True(ValidityDateRules.IsDateRangeValid(day, day, isPermanent: false));
        Assert.False(ValidityDateRules.IsDateRangeValid(day, day.AddDays(-1), isPermanent: false));
        Assert.True(ValidityDateRules.IsDateRangeValid(day, day.AddDays(-10), isPermanent: true));
    }

    [Fact]
    public void ComputeDuration_UnexpiredRenewal_ExtendsFromPriorEndAndKeepsStartImmediate()
    {
        var today = new DateTime(2026, 12, 24);
        var oldStart = new DateTime(2026, 1, 15);
        var oldEnd = new DateTime(2027, 1, 15); // 未到期，还剩 22 天

        var res = ValidityDateRules.ComputeDuration(oldStart, months: 12, today: today, renewalBaseEndDate: oldEnd);

        Assert.True(res.IsExtendedFromPriorEnd);
        Assert.Equal(oldStart, res.StartDate); // <= today，提前导入不会触发 NotStarted
        Assert.Equal(new DateTime(2028, 1, 15), res.EndDate); // 从旧到期日顺延 1 年，不截断剩余 22 天
    }

    [Fact]
    public void ComputeDuration_ExpiredRenewal_RestartsFromToday()
    {
        var today = new DateTime(2026, 12, 24);
        var oldStart = new DateTime(2025, 6, 1);
        var oldEnd = new DateTime(2026, 6, 1); // 已过期

        var res = ValidityDateRules.ComputeDuration(oldStart, months: 6, today: today, renewalBaseEndDate: oldEnd);

        Assert.False(res.IsExtendedFromPriorEnd);
        Assert.Equal(today, res.StartDate);
        Assert.Equal(today.AddMonths(6), res.EndDate);
    }

    [Fact]
    public void ToUtcBounds_EncodesEndOfDayAndPermanentNull()
    {
        var day = new DateTime(2026, 12, 24);
        var (start, end) = ValidityDateRules.ToUtcBounds(day, day, isPermanent: false, TimeZoneInfo.Utc);

        Assert.Equal(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero), start);
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 23, 59, 59, TimeSpan.Zero), end);

        var (_, permEnd) = ValidityDateRules.ToUtcBounds(day, day, isPermanent: true, TimeZoneInfo.Utc);
        Assert.Null(permEnd);
    }
}
