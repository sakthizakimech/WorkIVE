using HCM.Domain.Common;

namespace HCM.Domain.Leave;

/// <summary>Counts chargeable leave days, honoring weekends, holidays and half-day sessions.</summary>
public static class LeaveDaysCalculator
{
    public static decimal Calculate(DateOnly start, DateOnly end, HalfDaySession startSession, HalfDaySession endSession,
        bool countWeekends, bool countHolidays, IReadOnlyCollection<DayOfWeek> weekendDays, IReadOnlySet<DateOnly> holidays)
    {
        if (end < start) return 0;
        decimal total = 0;
        foreach (var day in new DateRange(start, end).Days())
        {
            if (!countWeekends && weekendDays.Contains(day.DayOfWeek)) continue;
            if (!countHolidays && holidays.Contains(day)) continue;
            decimal value = 1m;
            if (day == start && startSession != HalfDaySession.None) value = 0.5m;
            if (day == end && endSession != HalfDaySession.None && start != end) value = 0.5m;
            if (start == end && (startSession != HalfDaySession.None || endSession != HalfDaySession.None)) value = 0.5m;
            total += value;
        }
        return total;
    }
}

/// <summary>Computes entitlement credits for a year, including pro-rata on join/exit.</summary>
public static class LeaveAccrualCalculator
{
    /// <summary>Credit for one accrual period. Returns 0 when the employee is not employed in the period.</summary>
    public static decimal CreditForPeriod(LeavePolicy policy, DateOnly periodStart, DateOnly periodEnd, DateOnly hireDate, DateOnly? exitDate, decimal yearsOfService)
    {
        if (periodEnd < hireDate || (exitDate is not null && periodStart > exitDate)) return 0;
        var entitlement = policy.EntitlementFor(yearsOfService);
        var periodsPerYear = policy.AccrualFrequency switch
        {
            AccrualFrequency.Monthly => 12m,
            AccrualFrequency.Quarterly => 4m,
            AccrualFrequency.AnnualUpfront => 1m,
            _ => 0m
        };
        if (periodsPerYear == 0) return 0;
        var perPeriod = entitlement / periodsPerYear;
        var totalDays = periodEnd.DayNumber - periodStart.DayNumber + 1;
        var effectiveStart = policy.ProRataOnJoin && hireDate > periodStart ? hireDate : periodStart;
        var effectiveEnd = policy.ProRataOnExit && exitDate is not null && exitDate < periodEnd ? exitDate.Value : periodEnd;
        var employedDays = Math.Max(0, effectiveEnd.DayNumber - effectiveStart.DayNumber + 1);
        var credit = perPeriod * employedDays / totalDays;
        return policy.Round(credit);
    }

    /// <summary>Carry-forward amount from a closing balance applying the policy cap.</summary>
    public static decimal CarryForward(LeavePolicy policy, decimal closingBalance) =>
        closingBalance <= 0 ? 0 : Math.Min(closingBalance, policy.MaxCarryForward);
}
