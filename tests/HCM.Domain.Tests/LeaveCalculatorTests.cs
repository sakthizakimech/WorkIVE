using HCM.Domain.Leave;

namespace HCM.Domain.Tests;

public class LeaveDaysCalculatorTests
{
    private static readonly DayOfWeek[] UaeWeekend = [DayOfWeek.Saturday, DayOfWeek.Sunday];
    private static readonly HashSet<DateOnly> NoHolidays = [];

    [Fact]
    public void Excludes_weekends_when_not_counted()
    {
        // Mon 2 Feb 2026 – Sun 8 Feb 2026: five working days.
        var days = LeaveDaysCalculator.Calculate(new(2026, 2, 2), new(2026, 2, 8), HalfDaySession.None, HalfDaySession.None,
            countWeekends: false, countHolidays: false, UaeWeekend, NoHolidays);
        Assert.Equal(5m, days);
    }

    [Fact]
    public void Counts_every_calendar_day_when_weekends_and_holidays_count()
    {
        var holidays = new HashSet<DateOnly> { new(2026, 2, 4) };
        var days = LeaveDaysCalculator.Calculate(new(2026, 2, 2), new(2026, 2, 8), HalfDaySession.None, HalfDaySession.None,
            countWeekends: true, countHolidays: true, UaeWeekend, holidays);
        Assert.Equal(7m, days);
    }

    [Fact]
    public void Excludes_public_holidays()
    {
        var holidays = new HashSet<DateOnly> { new(2026, 2, 4) };
        var days = LeaveDaysCalculator.Calculate(new(2026, 2, 2), new(2026, 2, 6), HalfDaySession.None, HalfDaySession.None,
            countWeekends: false, countHolidays: false, UaeWeekend, holidays);
        Assert.Equal(4m, days);
    }

    [Fact]
    public void Single_half_day_is_half()
    {
        var d = new DateOnly(2026, 2, 3);
        Assert.Equal(0.5m, LeaveDaysCalculator.Calculate(d, d, HalfDaySession.FirstHalf, HalfDaySession.None, false, false, UaeWeekend, NoHolidays));
        Assert.Equal(0.5m, LeaveDaysCalculator.Calculate(d, d, HalfDaySession.None, HalfDaySession.SecondHalf, false, false, UaeWeekend, NoHolidays));
    }

    [Fact]
    public void Half_sessions_at_both_ends_reduce_a_range_by_one_day()
    {
        var days = LeaveDaysCalculator.Calculate(new(2026, 2, 2), new(2026, 2, 4), HalfDaySession.SecondHalf, HalfDaySession.FirstHalf,
            false, false, UaeWeekend, NoHolidays);
        Assert.Equal(2m, days);
    }

    [Fact]
    public void Reversed_range_counts_nothing()
    {
        Assert.Equal(0m, LeaveDaysCalculator.Calculate(new(2026, 2, 5), new(2026, 2, 2), HalfDaySession.None, HalfDaySession.None,
            false, false, UaeWeekend, NoHolidays));
    }
}

public class LeaveAccrualCalculatorTests
{
    private static LeavePolicy Policy(AccrualFrequency frequency, decimal entitlement, decimal rounding = 0.5m, Dictionary<int, decimal>? tiers = null, decimal maxCarry = 10)
    {
        var p = LeavePolicy.Create(Guid.NewGuid(), Guid.NewGuid(), "Annual", frequency, entitlement, new(2020, 1, 1));
        p.Configure(proRataJoin: true, proRataExit: true, minServiceMonths: 0, maxCarryForward: maxCarry, carryForwardExpiryMonths: 3,
            maxBalance: null, encashmentAllowed: false, maxEncashmentDays: 0, encashOnExit: true, roundingStep: rounding, serviceTiers: tiers, employmentType: null);
        return p;
    }

    [Fact]
    public void Monthly_accrual_is_a_twelfth_of_entitlement_rounded_down_to_step()
    {
        var credit = LeaveAccrualCalculator.CreditForPeriod(Policy(AccrualFrequency.Monthly, 30), new(2026, 3, 1), new(2026, 3, 31), new(2020, 1, 1), null, 6);
        Assert.Equal(2.5m, credit);
    }

    [Fact]
    public void Joining_mid_period_prorates_the_credit()
    {
        // Joined 16 April: 15 of 30 days employed => 1.25, rounded down to 1.0 with a 0.5 step.
        var credit = LeaveAccrualCalculator.CreditForPeriod(Policy(AccrualFrequency.Monthly, 30), new(2026, 4, 1), new(2026, 4, 30), new(2026, 4, 16), null, 0);
        Assert.Equal(1.0m, credit);
    }

    [Fact]
    public void No_credit_before_hire_or_after_exit()
    {
        var policy = Policy(AccrualFrequency.Monthly, 30);
        Assert.Equal(0m, LeaveAccrualCalculator.CreditForPeriod(policy, new(2026, 1, 1), new(2026, 1, 31), new(2026, 2, 1), null, 0));
        Assert.Equal(0m, LeaveAccrualCalculator.CreditForPeriod(policy, new(2026, 6, 1), new(2026, 6, 30), new(2020, 1, 1), new(2026, 5, 31), 6));
    }

    [Fact]
    public void Service_tiers_raise_entitlement()
    {
        var policy = Policy(AccrualFrequency.AnnualUpfront, 21, rounding: 0, tiers: new() { [5] = 30 });
        Assert.Equal(21m, LeaveAccrualCalculator.CreditForPeriod(policy, new(2026, 1, 1), new(2026, 12, 31), new(2023, 1, 1), null, 3));
        Assert.Equal(30m, LeaveAccrualCalculator.CreditForPeriod(policy, new(2026, 1, 1), new(2026, 12, 31), new(2015, 1, 1), null, 11));
    }

    [Theory]
    [InlineData(25, 10)]
    [InlineData(4.5, 4.5)]
    [InlineData(-2, 0)]
    public void Carry_forward_is_capped(decimal closing, decimal expected) =>
        Assert.Equal(expected, LeaveAccrualCalculator.CarryForward(Policy(AccrualFrequency.Monthly, 30), closing));

    [Fact]
    public void Invalid_rounding_step_is_rejected() =>
        Assert.ThrowsAny<HCM.Domain.Common.DomainException>(() => Policy(AccrualFrequency.Monthly, 30, rounding: 0.3m));
}
