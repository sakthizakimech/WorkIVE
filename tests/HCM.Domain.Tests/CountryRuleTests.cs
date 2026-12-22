using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Payroll;

namespace HCM.Domain.Tests;

internal static class RuleContext
{
    public static PayComponent Component(string code, bool social = false, bool recurring = true, PayComponentType type = PayComponentType.Earning)
    {
        var c = PayComponent.Create(Guid.NewGuid(), code, LocalizedText.Of(code, code), type, recurring ? CalculationMethod.Fixed : CalculationMethod.Input);
        c.Configure(taxable: true, recurring, prorated: true, gratuity: false, social, showOnPayslip: true, RoundingRule.Nearest, 2, null, null);
        return c;
    }

    public static PayrollCalculationContext Build(string country, (PayComponent Component, decimal Amount)[] pay, string? nationality = null, int? age = 35,
        int monthIndex = 1, decimal ytdTaxable = 0, decimal ytdTax = 0, string json = "{}", string? state = null, EmployeeTaxData? tax = null)
    {
        var amounts = pay.ToDictionary(p => p.Component.Code, p => p.Amount);
        var taxable = pay.Where(p => p.Component.Type == PayComponentType.Earning).Sum(p => p.Amount);
        return new PayrollCalculationContext(Guid.NewGuid(), country, nationality, new(2026, 4, 1), new(2026, 4, 30), monthIndex, new(2020, 1, 1), age, 6,
            amounts, pay.Select(p => p.Component).ToList(), taxable, ytdTaxable, ytdTax, json, state, tax);
    }

    public static decimal Line(IReadOnlyList<StatutoryLine> lines, string code) => lines.Single(l => l.Code == code).Amount;
}

public class SaudiPayrollRuleTests
{
    private readonly SaudiPayrollRule _rule = new();
    private static readonly PayComponent Basic = RuleContext.Component("BASIC", social: true);
    private static readonly PayComponent Housing = RuleContext.Component("HOUSING_SA", social: true);
    private static readonly PayComponent Transport = RuleContext.Component("TRANSPORT_SA");

    [Fact]
    public void Saudi_nationals_pay_annuities_and_saned_on_basic_plus_housing()
    {
        // Contribution wage 12,500 (transport excluded): 9% + 0.75% each side, employer hazards 2%.
        var lines = _rule.CalculateStatutory(RuleContext.Build("SA", [(Basic, 10000), (Housing, 2500), (Transport, 1000)], "SA"));
        Assert.Equal(1125m, RuleContext.Line(lines, "GOSI_ANN_EE"));
        Assert.Equal(93.75m, RuleContext.Line(lines, "GOSI_SANED_EE"));
        Assert.Equal(1125m, RuleContext.Line(lines, "GOSI_ANN_ER"));
        Assert.Equal(93.75m, RuleContext.Line(lines, "GOSI_SANED_ER"));
        Assert.Equal(250m, RuleContext.Line(lines, "GOSI_OH_ER"));
    }

    [Fact]
    public void Expatriates_have_only_employer_occupational_hazards()
    {
        var lines = _rule.CalculateStatutory(RuleContext.Build("SA", [(Basic, 10000), (Housing, 2500)], "IN"));
        Assert.Equal(250m, Assert.Single(lines).Amount);
        Assert.Equal("GOSI_OH_ER", lines[0].Code);
    }

    [Fact]
    public void Contribution_wage_is_capped()
    {
        var lines = _rule.CalculateStatutory(RuleContext.Build("SA", [(Basic, 50000), (Housing, 12500)], "SA"));
        Assert.Equal(4050m, RuleContext.Line(lines, "GOSI_ANN_EE")); // 9% of 45,000
    }

    private static EndOfServiceContext Eos(int years, TerminationType type, decimal wage = 12000)
    {
        var hire = new DateOnly(2016, 1, 1);
        return new("SA", hire, hire.AddDays(years * 365 - 1), wage, wage, type, ContractType.Unlimited, 0, "");
    }

    [Fact]
    public void Award_is_half_a_month_for_five_years_then_a_full_month()
    {
        // 12,000 / 2 × 5 + 12,000 × 3 = 66,000.
        Assert.Equal(66000m, _rule.CalculateEndOfService(Eos(8, TerminationType.Termination)).Amount);
    }

    [Theory]
    [InlineData(1, 0)]          // under 2 years: nothing
    [InlineData(3, 6000)]       // 18,000 × 1/3
    [InlineData(8, 44000)]      // 66,000 × 2/3
    [InlineData(12, 114000)]    // full: 30,000 + 84,000
    public void Resignation_reduces_the_award_by_length_of_service(int years, decimal expected) =>
        Assert.Equal(expected, _rule.CalculateEndOfService(Eos(years, TerminationType.Resignation)).Amount);
}

public class UkPayrollRuleTests
{
    private readonly UkPayrollRule _rule = new();
    private static readonly PayComponent Basic = RuleContext.Component("BASIC");

    [Fact]
    public void Tax_year_starts_in_april_and_tax_is_paye()
    {
        Assert.Equal(4, _rule.TaxYearStartMonth);
        Assert.Contains("PAYE", _rule.IncomeTaxCodes);
    }

    [Fact]
    public void First_month_of_a_60k_salary()
    {
        var lines = _rule.CalculateStatutory(RuleContext.Build("GB", [(Basic, 5000)]));
        // Taxable 5,000 − 1,047.50 = 3,952.50: 3,141.67 at 20% + 810.83 at 40%.
        Assert.Equal(952.66m, RuleContext.Line(lines, "PAYE"), 2);
        // NI: (4,189.17 − 1,047.50) × 8% + (5,000 − 4,189.17) × 2%.
        Assert.Equal(267.55m, RuleContext.Line(lines, "NI_EE"), 2);
        Assert.Equal(687.50m, RuleContext.Line(lines, "NI_ER"), 2); // (5,000 − 416.67) × 15%
        // Pension on qualifying earnings 4,189.17 − 520 = 3,669.17.
        Assert.Equal(183.46m, RuleContext.Line(lines, "PENSION_EE"), 2);
        Assert.Equal(110.08m, RuleContext.Line(lines, "PENSION_ER"), 2);
    }

    [Fact]
    public void Paye_is_cumulative_across_the_tax_year()
    {
        // Month 2: pay to date 10,000, allowance to date 2,095 → tax due 1,905.33 less 952.66 already paid.
        var lines = _rule.CalculateStatutory(RuleContext.Build("GB", [(Basic, 5000)], monthIndex: 2, ytdTaxable: 5000, ytdTax: 952.66m));
        Assert.Equal(952.67m, RuleContext.Line(lines, "PAYE"), 2);
    }

    [Fact]
    public void Without_pay_history_mid_year_tax_uses_the_month_1_basis()
    {
        // Month 8 with no earlier pay: taxed like month 1 rather than receiving eight months of allowance at once.
        var lines = _rule.CalculateStatutory(RuleContext.Build("GB", [(Basic, 5000)], monthIndex: 8));
        Assert.Equal(952.66m, RuleContext.Line(lines, "PAYE"), 2);
    }

    [Fact]
    public void Low_earners_pay_no_tax_or_employee_ni()
    {
        var lines = _rule.CalculateStatutory(RuleContext.Build("GB", [(Basic, 1000)]));
        Assert.DoesNotContain(lines, l => l.Code is "PAYE" or "NI_EE");
    }

    [Fact]
    public void Statutory_redundancy_pay_by_age_band_with_weekly_cap()
    {
        // Age 45 at exit, 10 complete years: ages 44–41 at 1.5 weeks, 40–35 at 1 week = 12 weeks × 719 cap.
        var ctx = new EndOfServiceContext("GB", new(2016, 1, 1), new(2026, 1, 1), 5000, 5000, TerminationType.Redundancy, ContractType.Unlimited, 0, "", 45);
        Assert.Equal(8628m, _rule.CalculateEndOfService(ctx).Amount);
        Assert.Equal(0m, _rule.CalculateEndOfService(ctx with { TerminationType = TerminationType.Resignation }).Amount);
        Assert.Equal(0m, _rule.CalculateEndOfService(ctx with { HireDate = new(2024, 6, 1) }).Amount);
    }
}

public class SingaporePayrollRuleTests
{
    private readonly SingaporePayrollRule _rule = new();
    private static readonly PayComponent Basic = RuleContext.Component("BASIC");
    private static readonly PayComponent Allowance = RuleContext.Component("FIXED_ALW_SG");
    private static readonly PayComponent Aws = RuleContext.Component("AWS_SG", recurring: false);

    [Fact]
    public void Cpf_for_citizens_up_to_55()
    {
        var lines = _rule.CalculateStatutory(RuleContext.Build("SG", [(Basic, 6000), (Allowance, 1000)], "SG", age: 30));
        Assert.Equal(1400m, RuleContext.Line(lines, "CPF_EE")); // 20% of 7,000
        Assert.Equal(1190m, RuleContext.Line(lines, "CPF_ER")); // 17%
        Assert.Equal(11.25m, RuleContext.Line(lines, "SDL_ER")); // 17.50 capped
    }

    [Fact]
    public void Ordinary_wages_are_capped_monthly_and_additional_wages_yearly()
    {
        // OW 9,000 capped at 8,000; AW 9,000 capped at 102,000 − 12 × 8,000 = 6,000. CPF on 14,000.
        var lines = _rule.CalculateStatutory(RuleContext.Build("SG", [(Basic, 9000), (Aws, 9000)], "SG", age: 30));
        Assert.Equal(2800m, RuleContext.Line(lines, "CPF_EE"));
        Assert.Equal(2380m, RuleContext.Line(lines, "CPF_ER"));
    }

    [Fact]
    public void Rates_fall_with_age()
    {
        var lines = _rule.CalculateStatutory(RuleContext.Build("SG", [(Basic, 7000)], "SG", age: 58));
        Assert.Equal(1260m, RuleContext.Line(lines, "CPF_EE")); // 18%
        Assert.Equal(1120m, RuleContext.Line(lines, "CPF_ER")); // 16%
    }

    [Fact]
    public void Employee_share_phases_in_between_500_and_750()
    {
        var lines = _rule.CalculateStatutory(RuleContext.Build("SG", [(Basic, 600)], "SG", age: 30));
        Assert.Equal(60m, RuleContext.Line(lines, "CPF_EE"));  // 0.6 × (600 − 500)
        Assert.Equal(102m, RuleContext.Line(lines, "CPF_ER")); // 17% of 600
        Assert.Equal(2m, RuleContext.Line(lines, "SDL_ER"));   // minimum levy
    }

    [Fact]
    public void Foreigners_have_no_cpf_but_the_levy_applies()
    {
        var lines = _rule.CalculateStatutory(RuleContext.Build("SG", [(Basic, 7000)], "IN"));
        Assert.Equal("SDL_ER", Assert.Single(lines).Code);
    }
}

public class UsPayrollRuleTests
{
    private readonly UsPayrollRule _rule = new();
    private static readonly PayComponent Basic = RuleContext.Component("BASIC");

    [Fact]
    public void Federal_withholding_and_fica_for_a_120k_salary()
    {
        var lines = _rule.CalculateStatutory(RuleContext.Build("US", [(Basic, 10000)]));
        // (120,000 − 16,100) = 103,900: 1,240 + 4,560 + 11,770 = 17,570 a year.
        Assert.Equal(1464.17m, RuleContext.Line(lines, "FIT"));
        Assert.Equal(620m, RuleContext.Line(lines, "SS_EE"));
        Assert.Equal(620m, RuleContext.Line(lines, "SS_ER"));
        Assert.Equal(145m, RuleContext.Line(lines, "MEDICARE_EE"));
        Assert.Equal(42m, RuleContext.Line(lines, "FUTA_ER")); // 0.6% of the first 7,000
    }

    [Fact]
    public void Social_security_stops_at_the_wage_base()
    {
        var lines = _rule.CalculateStatutory(RuleContext.Build("US", [(Basic, 10000)], ytdTaxable: 180000));
        Assert.Equal(279m, RuleContext.Line(lines, "SS_EE")); // 6.2% of the remaining 4,500
        Assert.DoesNotContain(lines, l => l.Code == "FUTA_ER");
    }

    [Fact]
    public void Additional_medicare_above_200k()
    {
        var lines = _rule.CalculateStatutory(RuleContext.Build("US", [(Basic, 10000)], ytdTaxable: 195000));
        Assert.Equal(190m, RuleContext.Line(lines, "MEDICARE_EE")); // 145 + 0.9% of 5,000
        Assert.Equal(145m, RuleContext.Line(lines, "MEDICARE_ER"));
        Assert.DoesNotContain(lines, l => l.Code == "SS_EE");
    }

    [Fact]
    public void State_tax_only_where_a_rate_is_configured()
    {
        var json = """{"stateTaxRates":{"CO":0.044}}""";
        Assert.Equal(440m, RuleContext.Line(_rule.CalculateStatutory(RuleContext.Build("US", [(Basic, 10000)], json: json, state: "CO")), "SIT"));
        Assert.DoesNotContain(_rule.CalculateStatutory(RuleContext.Build("US", [(Basic, 10000)], json: json, state: "TX")), l => l.Code == "SIT");
    }

    [Fact]
    public void No_statutory_severance() =>
        Assert.Equal(0m, _rule.CalculateEndOfService(new("US", new(2015, 1, 1), new(2026, 1, 1), 10000, 10000, TerminationType.Termination, ContractType.Unlimited, 0, "")).Amount);
}
