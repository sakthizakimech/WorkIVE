using HCM.Domain.Employees;
using HCM.Domain.Payroll;

namespace HCM.Domain.Tests;

public class GratuityRuleTests
{
    private static GratuityRule Rule(GratuityDayBasis basis = GratuityDayBasis.Calendar365, decimal? cap = null, GratuityFactor[]? resignation = null, decimal min = 1)
    {
        var r = GratuityRule.Create(Guid.NewGuid(), "co-plan", "Company plan", "AE", null, new(2020, 1, 1));
        r.Update("Company plan", new(2020, 1, 1), null, basis, min, cap, [new(0, 21), new(5, 30)], resignation, true, true);
        return r;
    }

    private static readonly DateOnly Start = new(2018, 1, 1);
    private static DateOnly After(decimal years) => Start.AddDays((int)Math.Round(years * 365m) - 1);

    [Fact]
    public void Slabs_pay_days_per_year_for_the_years_in_each_slab()
    {
        // 7 years: 21 days × 5 + 30 days × 2 = 165 days of 10,000 × 12 / 365.
        var r = Rule().Calculate(Start, After(7), 0, 10000, 12000, TerminationType.Termination);
        Assert.Equal(54246.58m, r.Amount);
        Assert.Equal(7m, r.ServiceYears);
    }

    [Fact]
    public void Thirty_day_month_basis_uses_monthly_pay_over_thirty()
        => Assert.Equal(7000m, Rule(GratuityDayBasis.Month30).Calculate(Start, After(1), 0, 10000, 12000, TerminationType.Termination).Amount);

    [Fact]
    public void Minimum_service_cap_absconding_and_unpaid_leave()
    {
        Assert.Equal(0, Rule().Calculate(Start, After(0.5m), 0, 10000, 12000, TerminationType.Termination).Amount);
        Assert.Equal(0, Rule().Calculate(Start, After(10), 0, 10000, 12000, TerminationType.Absconding).Amount);
        Assert.Equal(24000m, Rule(cap: 2).Calculate(Start, After(10), 0, 10000, 12000, TerminationType.Termination).Amount);
        // 30 unpaid days push one year below the minimum.
        Assert.Equal(0, Rule().Calculate(Start, After(1), 30, 10000, 12000, TerminationType.Termination).Amount);
    }

    [Fact]
    public void Resignation_pays_the_share_for_the_service_reached()
    {
        GratuityFactor[] shares = [new(1, 0.3333m), new(3, 0.6667m), new(5, 1m)];
        var full = Rule().Calculate(Start, After(4), 0, 10000, 12000, TerminationType.Termination).Amount;
        var resigned = Rule(resignation: shares).Calculate(Start, After(4), 0, 10000, 12000, TerminationType.Resignation).Amount;
        Assert.Equal(Math.Round(full * 0.6667m, 2), resigned);
        Assert.Equal(full, Rule(resignation: shares).Calculate(Start, After(4), 0, 10000, 12000, TerminationType.Termination).Amount);
    }

    [Fact]
    public void Rules_need_valid_slabs_and_shares()
    {
        var r = GratuityRule.Create(Guid.NewGuid(), "X", "X", "AE", null, new(2020, 1, 1));
        Assert.Throws<HCM.Domain.Common.DomainException>(() => r.Update("X", new(2020, 1, 1), null, GratuityDayBasis.Calendar365, 0, null, [], null, true, true));
        Assert.Throws<HCM.Domain.Common.DomainException>(() => r.Update("X", new(2020, 1, 1), null, GratuityDayBasis.Calendar365, 0, null, [new(0, 21), new(0, 30)], null, true, true));
        Assert.Throws<HCM.Domain.Common.DomainException>(() => r.Update("X", new(2020, 1, 1), null, GratuityDayBasis.Calendar365, 0, null, [new(0, 21)], [new(1, 1.5m)], true, true));
    }
}
