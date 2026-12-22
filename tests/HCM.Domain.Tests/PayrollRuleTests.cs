using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Payroll;

namespace HCM.Domain.Tests;

public class UaePayrollRuleTests
{
    private readonly UaePayrollRule _rule = new();

    private static EndOfServiceContext Eos(DateOnly hire, DateOnly last, decimal basic, decimal gross, TerminationType type = TerminationType.Resignation, decimal unpaid = 0) =>
        new("AE", hire, last, basic, gross, type, ContractType.Unlimited, unpaid, "");

    [Fact]
    public void No_gratuity_below_one_year()
    {
        var r = _rule.CalculateEndOfService(Eos(new(2025, 6, 1), new(2026, 3, 31), 10000, 15000));
        Assert.Equal(0m, r.Amount);
    }

    [Fact]
    public void Twenty_one_days_per_year_for_first_five_years()
    {
        // Exactly 3 × 365 days of service.
        var hire = new DateOnly(2023, 1, 1);
        var r = _rule.CalculateEndOfService(Eos(hire, hire.AddDays(3 * 365 - 1), 10000, 15000));
        var daily = 10000m * 12 / 365;
        Assert.Equal(Math.Round(daily * 21 * 3, 2, MidpointRounding.AwayFromZero), r.Amount);
        Assert.Equal(3m, r.ServiceYears);
    }

    [Fact]
    public void Thirty_days_per_year_beyond_five_years()
    {
        // 7 × 365 days of service.
        var hire = new DateOnly(2019, 1, 1);
        var last = hire.AddDays(7 * 365 - 1);
        var r = _rule.CalculateEndOfService(Eos(hire, last, 10000, 15000));
        var daily = 10000m * 12 / 365;
        Assert.Equal(Math.Round(daily * (21 * 5 + 30 * 2), 2, MidpointRounding.AwayFromZero), r.Amount);
    }

    [Fact]
    public void Gratuity_is_capped_at_two_years_wage()
    {
        var hire = new DateOnly(1990, 1, 1);
        var r = _rule.CalculateEndOfService(Eos(hire, new(2026, 1, 1), 20000, 20000));
        Assert.Equal(20000m * 24, r.Amount);
    }

    [Fact]
    public void Unpaid_leave_is_excluded_from_service()
    {
        // 400 days of service minus 60 unpaid days falls under one year.
        var hire = new DateOnly(2025, 1, 1);
        var r = _rule.CalculateEndOfService(Eos(hire, hire.AddDays(399), 10000, 15000, unpaid: 60));
        Assert.Equal(0m, r.Amount);
    }

    [Fact]
    public void Absconding_forfeits_gratuity()
    {
        var r = _rule.CalculateEndOfService(Eos(new(2018, 1, 1), new(2026, 1, 1), 10000, 15000, TerminationType.Absconding));
        Assert.Equal(0m, r.Amount);
    }

    [Fact]
    public void Pension_applies_to_uae_nationals_only_and_respects_the_floor()
    {
        var basic = PayComponent.Create(Guid.NewGuid(), "BASIC", new LocalizedText("Basic"), PayComponentType.Earning, CalculationMethod.Fixed);
        basic.Configure(true, true, true, true, socialSecurity: true, true, RoundingRule.None, 2, null, null);
        // Registered under the 2023 law: employee 11%, private-sector employer 12.5%, floor 3,000.
        PayrollCalculationContext Ctx(string? nationality, decimal amount) => new(Guid.NewGuid(), "AE", nationality, new(2026, 1, 1), new(2026, 1, 31), 1,
            new(2024, 1, 1), 35, 2, new Dictionary<string, decimal> { ["BASIC"] = amount }, [basic], amount, 0, 0, "", null);

        Assert.Empty(_rule.CalculateStatutory(Ctx("IN", 20000)));
        var lines = _rule.CalculateStatutory(Ctx("AE", 20000));
        Assert.Equal(2200m, lines.Single(l => l.Code == "GPSSA_EE").Amount);
        Assert.Equal(2500m, lines.Single(l => l.Code == "GPSSA_ER").Amount);
        // Government sector employers pay 15%.
        Assert.Equal(3000m, _rule.CalculateStatutory(Ctx("AE", 20000) with { StatutoryJson = "{\"sector\":\"government\"}" }).Single(l => l.Code == "GPSSA_ER").Amount);
        // Registered before 31 October 2023 (here by the recorded registration date): employee 5%.
        var old = Ctx("AE", 20000) with { Profile = new StatutoryProfile(new DateOnly(2015, 3, 1), SgShgFund.None, SgPassType.None) };
        Assert.Equal(1000m, _rule.CalculateStatutory(old).Single(l => l.Code == "GPSSA_EE").Amount);
        // Below the 3,000 floor the floor is used.
        Assert.Equal(330m, _rule.CalculateStatutory(Ctx("AE", 1000)).Single(l => l.Code == "GPSSA_EE").Amount);
    }
}

public class IndiaPayrollRuleTests
{
    private static readonly IReadOnlyList<IndiaPayrollRule.TaxSlab> Slabs =
    [
        new(400000, 0), new(800000, 0.05m), new(1200000, 0.10m), new(1600000, 0.15m), new(2000000, 0.20m), new(2400000, 0.25m), new(decimal.MaxValue, 0.30m)
    ];

    [Fact]
    public void Income_within_rebate_limit_pays_no_tax() =>
        Assert.Equal(0m, IndiaPayrollRule.AnnualTax(1275000, Slabs, 75000, 1200000, 0.04m));

    [Fact]
    public void Marginal_relief_caps_tax_just_above_the_rebate_limit()
    {
        // Taxable 1,210,000: slab tax 61,000 but relief limits it to the 10,000 above the limit (+4% cess).
        Assert.Equal(10400m, IndiaPayrollRule.AnnualTax(1285000, Slabs, 75000, 1200000, 0.04m));
    }

    [Fact]
    public void Progressive_slabs_with_cess()
    {
        // Taxable 2,000,000 => 0 + 20k + 40k + 60k + 80k = 200,000; +4% cess.
        Assert.Equal(208000m, IndiaPayrollRule.AnnualTax(2075000, Slabs, 75000, 1200000, 0.04m));
    }

    [Fact]
    public void Gratuity_requires_five_years_and_rounds_part_years()
    {
        var rule = new IndiaPayrollRule();
        var none = rule.CalculateEndOfService(new("IN", new(2022, 1, 1), new(2026, 1, 1), 50000, 80000, TerminationType.Resignation, ContractType.Unlimited, 0, ""));
        Assert.Equal(0m, none.Amount);

        // 6 years 7 months counts as 7 years: 15/26 × 52,000 × 7 = 210,000.
        var r = rule.CalculateEndOfService(new("IN", new(2019, 1, 1), new(2025, 7, 31), 52000, 80000, TerminationType.Resignation, ContractType.Unlimited, 0, ""));
        Assert.Equal(210000m, r.Amount);
    }

    [Fact]
    public void Death_in_service_is_eligible_regardless_of_tenure()
    {
        var r = new IndiaPayrollRule().CalculateEndOfService(new("IN", new(2024, 1, 1), new(2026, 1, 1), 26000, 40000, TerminationType.Death, ContractType.Unlimited, 0, ""));
        Assert.Equal(30000m, r.Amount);
    }
}
