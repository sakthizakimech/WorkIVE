using HCM.Domain.Payroll;

namespace HCM.Domain.Tests;

/// <summary>Country schemes beyond tax and pension: India LWF/EDLI/bonus, UK SSP/SMP, Singapore SHG and levy, US state tax and SUTA, GOSI by registration.</summary>
public class CountrySchemeTests
{
    private static readonly PayComponent Basic = RuleContext.Component("BASIC", social: true);

    [Fact]
    public void India_adds_edli_admin_charges_and_labour_welfare_fund_in_contribution_months()
    {
        var rule = new IndiaPayrollRule();
        var june = RuleContext.Build("IN", [(Basic, 30000)], state: "MH") with { PeriodStart = new(2026, 6, 1), PeriodEnd = new(2026, 6, 30) };
        var lines = rule.CalculateStatutory(june);
        Assert.Equal(75m, RuleContext.Line(lines, "EDLI_ER")); // 0.5% of 15,000
        Assert.Equal(75m, RuleContext.Line(lines, "PF_ADMIN_ER"));
        Assert.Equal(25m, RuleContext.Line(lines, "LWF_EE"));
        Assert.Equal(75m, RuleContext.Line(lines, "LWF_ER"));
        // Not a contribution month in Maharashtra.
        Assert.DoesNotContain(rule.CalculateStatutory(RuleContext.Build("IN", [(Basic, 30000)], state: "MH")), l => l.Code == "LWF_EE");
    }

    [Fact]
    public void India_pays_statutory_bonus_only_when_switched_on_and_within_the_ceiling()
    {
        var rule = new IndiaPayrollRule();
        Assert.DoesNotContain(rule.CalculateStatutory(RuleContext.Build("IN", [(Basic, 18000)])), l => l.Code == "STAT_BONUS");
        var lines = rule.CalculateStatutory(RuleContext.Build("IN", [(Basic, 18000)], json: "{\"bonusMode\":\"monthly\"}"));
        Assert.Equal(583m, RuleContext.Line(lines, "STAT_BONUS")); // 8.33% of 7,000
        Assert.DoesNotContain(rule.CalculateStatutory(RuleContext.Build("IN", [(Basic, 25000)], json: "{\"bonusMode\":\"monthly\"}")), l => l.Code == "STAT_BONUS");
    }

    [Fact]
    public void Uk_pays_ssp_and_smp_for_unpaid_absence()
    {
        var rule = new UkPayrollRule();
        // April 2026: 6–10 April unpaid sick (5 qualifying days); salary 2,600 a month (AWE 600).
        var sick = RuleContext.Build("GB", [(Basic, 2600)]) with
        {
            Absences = [new AbsenceSpan("SICK", false, new(2026, 4, 6), new(2026, 4, 10), 5)], ContractualMonthlyGross = 2600
        };
        Assert.Equal(123.25m, RuleContext.Line(rule.CalculateStatutory(sick), "SSP"));
        // Paid company sick leave: no SSP on top.
        Assert.DoesNotContain(rule.CalculateStatutory(sick with { Absences = [new AbsenceSpan("SICK", true, new(2026, 4, 6), new(2026, 4, 10), 5)] }), l => l.Code == "SSP");
        // Maternity from 1 April: the whole month falls in the first six weeks at 90% of AWE (600 × 0.9 / 7 per day × 30 days).
        var mat = sick with { Absences = [new AbsenceSpan("MATERNITY", false, new(2026, 4, 1), new(2026, 12, 31), 275)] };
        Assert.Equal(Math.Round(600m * 0.9m / 7m * 30m, 2), RuleContext.Line(rule.CalculateStatutory(mat), "SMP"));
    }

    [Fact]
    public void Singapore_deducts_the_self_help_group_fund_and_charges_the_levy()
    {
        var rule = new SingaporePayrollRule();
        var ctx = RuleContext.Build("SG", [(Basic, 5000)], nationality: "SG") with { Profile = new StatutoryProfile(null, SgShgFund.Mbmf, SgPassType.None) };
        Assert.Equal(19.50m, RuleContext.Line(rule.CalculateStatutory(ctx), "SHG_MBMF"));
        var foreigner = RuleContext.Build("SG", [(Basic, 3500)], nationality: "IN") with { Profile = new StatutoryProfile(null, SgShgFund.Sinda, SgPassType.SPass) };
        var lines = rule.CalculateStatutory(foreigner);
        Assert.Equal(7m, RuleContext.Line(lines, "SHG_SINDA"));
        Assert.Equal(650m, RuleContext.Line(lines, "FWL_ER"));
        Assert.DoesNotContain(lines, l => l.Code == "CPF_EE");
    }

    [Fact]
    public void Us_applies_state_brackets_suta_and_california_sdi()
    {
        var rule = new UsPayrollRule();
        var ca = rule.CalculateStatutory(RuleContext.Build("US", [(Basic, 5000)], state: "CA"));
        Assert.True(RuleContext.Line(ca, "SIT") > 0);
        Assert.Equal(170m, RuleContext.Line(ca, "SUTA_ER")); // 3.4% of 5,000 (within the 7,000 base)
        Assert.Equal(65m, RuleContext.Line(ca, "CA_SDI"));
        // SUTA stops at the wage base.
        Assert.Equal(68m, RuleContext.Line(rule.CalculateStatutory(RuleContext.Build("US", [(Basic, 5000)], state: "CA", ytdTaxable: 5000)), "SUTA_ER"));
        Assert.Equal(Math.Round(5000m * 0.0307m, 2), RuleContext.Line(rule.CalculateStatutory(RuleContext.Build("US", [(Basic, 5000)], state: "PA")), "SIT"));
        Assert.DoesNotContain(rule.CalculateStatutory(RuleContext.Build("US", [(Basic, 5000)], state: "TX")), l => l.Code == "SIT");
    }

    [Fact]
    public void Saudi_annuity_rate_depends_on_registration_date()
    {
        var rule = new SaudiPayrollRule();
        var basic = RuleContext.Component("BASIC", social: true);
        // Registered before July 2024: 9%.
        Assert.Equal(900m, RuleContext.Line(rule.CalculateStatutory(RuleContext.Build("SA", [(basic, 10000)], nationality: "SA")), "GOSI_ANN_EE"));
        // Registered in 2025 under the new law, paid in April 2026: 9% + one 0.5-point step (July 2025).
        var newer = RuleContext.Build("SA", [(basic, 10000)], nationality: "SA") with { Profile = new StatutoryProfile(new DateOnly(2025, 2, 1), SgShgFund.None, SgPassType.None) };
        Assert.Equal(950m, RuleContext.Line(rule.CalculateStatutory(newer), "GOSI_ANN_EE"));
        Assert.Equal(1100m, RuleContext.Line(rule.CalculateStatutory(newer with { PeriodEnd = new(2029, 1, 31) }), "GOSI_ANN_ER"));
    }
}
