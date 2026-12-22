using System.Text.Json.Nodes;
using HCM.Domain.Payroll;

namespace HCM.Domain.Tests;

public class StatutoryRuleSetTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Company = Guid.NewGuid();

    [Fact]
    public void Resolves_the_sets_in_force_on_a_date_with_company_over_country()
    {
        const string baseJson = """{"a":1,"n":{"x":1,"y":2}}""";
        StatutoryRuleSet[] sets =
        [
            StatutoryRuleSet.Create(Tenant, "AE", null, new(2026, 1, 1), """{"a":2,"n":{"x":5}}""", null),
            StatutoryRuleSet.Create(Tenant, "AE", null, new(2027, 1, 1), """{"a":3}""", null),
            StatutoryRuleSet.Create(Tenant, "AE", Company, new(2026, 6, 1), """{"b":9,"a":4}""", null),
            StatutoryRuleSet.Create(Tenant, "SA", null, new(2020, 1, 1), """{"a":99}""", null)
        ];
        JsonNode At(DateOnly d, Guid? le = null) => JsonNode.Parse(StatutoryRuleSet.Resolve(baseJson, sets, "AE", le, d))!;

        Assert.Equal(1, (int)At(new(2025, 12, 31))["a"]!);
        var jan = At(new(2026, 3, 1), Company);
        Assert.Equal(2, (int)jan["a"]!);
        Assert.Equal(5, (int)jan["n"]!["x"]!);
        Assert.Equal(2, (int)jan["n"]!["y"]!);
        Assert.Null(jan["b"]);
        var july = At(new(2026, 7, 1), Company);
        Assert.Equal(4, (int)july["a"]!);
        Assert.Equal(9, (int)july["b"]!);
        Assert.Equal(2, (int)At(new(2026, 7, 1))["a"]!);
        // Each country set replaces the previous one: the 2027 set is laid over the base, not over the 2026 set.
        var next = At(new(2027, 2, 1));
        Assert.Equal(3, (int)next["a"]!);
        Assert.Equal(1, (int)next["n"]!["x"]!);
    }

    [Fact]
    public void Refuses_json_that_is_not_an_object()
    {
        Assert.Throws<HCM.Domain.Common.DomainException>(() => StatutoryRuleSet.Create(Tenant, "AE", null, new(2026, 1, 1), "[1]", null));
        Assert.Throws<HCM.Domain.Common.DomainException>(() => StatutoryRuleSet.Create(Tenant, "AE", null, new(2026, 1, 1), "{oops", null));
    }
}

public class GccPensionExtensionTests
{
    private static readonly PayComponent Basic = RuleContext.Component("BASIC", social: true);

    [Fact]
    public void A_Saudi_national_in_the_UAE_contributes_to_the_Saudi_scheme()
    {
        var lines = new UaePayrollRule().CalculateStatutory(RuleContext.Build("AE", [(Basic, 20000)], "SA"));
        Assert.Equal(1800m, RuleContext.Line(lines, "GCC_PENSION_EE"));
        Assert.Equal(1800m, RuleContext.Line(lines, "GCC_PENSION_ER"));
        Assert.DoesNotContain(lines, l => l.Code.StartsWith("GPSSA"));
    }

    [Fact]
    public void Home_scheme_rates_can_be_overridden_and_the_extension_turned_off()
    {
        var rule = new UaePayrollRule();
        var kw = rule.CalculateStatutory(RuleContext.Build("AE", [(Basic, 20000)], "KW", json: """{"gccExtension":{"KW":{"employeeRate":0.1}}}"""));
        Assert.Equal(2000m, RuleContext.Line(kw, "GCC_PENSION_EE"));
        Assert.Empty(rule.CalculateStatutory(RuleContext.Build("AE", [(Basic, 20000)], "KW", json: """{"gccExtension":{"enabled":false}}""")));
        Assert.Empty(rule.CalculateStatutory(RuleContext.Build("AE", [(Basic, 20000)], "IN")));
    }

    [Fact]
    public void An_Emirati_in_Saudi_Arabia_contributes_to_the_UAE_scheme_and_the_employer_pays_hazards()
    {
        var lines = new SaudiPayrollRule().CalculateStatutory(RuleContext.Build("SA", [(Basic, 12500)], "AE"));
        Assert.Equal(1375m, RuleContext.Line(lines, "GCC_PENSION_EE"));
        Assert.Equal(1875m, RuleContext.Line(lines, "GCC_PENSION_ER"));
        Assert.Equal(250m, RuleContext.Line(lines, "GOSI_OH_ER"));
        Assert.DoesNotContain(lines, l => l.Code == "GOSI_ANN_EE");
    }
}

public class UkNationRateTests
{
    private readonly UkPayrollRule _rule = new();
    private static readonly PayComponent Basic = RuleContext.Component("BASIC");
    private static EmployeeTaxData Uk(string code) => EmployeeTaxData.Default with { UkTaxCode = code };
    private decimal Paye(string code, decimal pay) => RuleContext.Line(_rule.CalculateStatutory(RuleContext.Build("GB", [(Basic, pay)], tax: Uk(code))), "PAYE");

    [Fact]
    public void Scottish_codes_use_Scottish_bands()
    {
        // Month 1: 5,000 less 1,048.25 allowance = 3,951.75 over starter, basic, intermediate and higher bands.
        Assert.Equal(1100.83m, Paye("S1257L", 5000));
        Assert.Equal(952.36m, Paye("1257L", 5000));
    }

    [Fact]
    public void Welsh_codes_follow_the_rest_of_the_UK_unless_set_otherwise()
    {
        Assert.Equal(Paye("1257L", 5000), Paye("C1257L", 5000));
        var custom = _rule.CalculateStatutory(RuleContext.Build("GB", [(Basic, 5000)], json: """{"welshTaxBands":[{"upTo":37700,"rate":0.21},{"rate":0.41}]}""", tax: Uk("C1257L")));
        Assert.True(RuleContext.Line(custom, "PAYE") > Paye("1257L", 5000));
    }

    [Theory]
    [InlineData("SBR", 600)]
    [InlineData("SD0", 630)]
    [InlineData("SD1", 1260)]
    [InlineData("SD2", 1350)]
    [InlineData("SD3", 1440)]
    public void Scottish_flat_rate_codes(string code, decimal expected) => Assert.Equal(expected, Paye(code, 3000));
}
