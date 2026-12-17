using HCM.Domain.Common;
using HCM.Domain.Payroll;

namespace HCM.Domain.Tests;

public class UkTaxCodeTests
{
    private readonly UkPayrollRule _rule = new();
    private static readonly PayComponent Basic = RuleContext.Component("BASIC");
    private static EmployeeTaxData Uk(string? code, params string[] loans) => EmployeeTaxData.Default with { UkTaxCode = code, UkStudentLoanPlans = loans };

    [Theory]
    [InlineData("1257L", 12579, false, false)]
    [InlineData("S1257L", 12579, false, true)]
    [InlineData("1257LM1", 12579, true, false)]
    [InlineData("1257L W1", 12579, true, false)]
    [InlineData("K475", -4759, false, false)]
    [InlineData("0T", 0, false, false)]
    public void Parses_tax_codes(string code, decimal allowance, bool nonCumulative, bool scottish)
    {
        var c = UkTaxCodes.Parse(code)!;
        Assert.Equal(allowance, c.Allowance);
        Assert.Equal(nonCumulative, c.NonCumulative);
        Assert.Equal(scottish, c.Scottish);
    }

    [Theory]
    [InlineData("X99")]
    [InlineData("1257")]
    [InlineData("BRX1")]
    public void Rejects_invalid_codes(string code) => Assert.Null(UkTaxCodes.Parse(code));

    [Fact]
    public void BR_taxes_all_pay_at_the_basic_rate()
        => Assert.Equal(600m, RuleContext.Line(_rule.CalculateStatutory(RuleContext.Build("GB", [(Basic, 3000)], tax: Uk("BR"))), "PAYE"));

    [Fact]
    public void NT_deducts_no_tax()
        => Assert.DoesNotContain(_rule.CalculateStatutory(RuleContext.Build("GB", [(Basic, 3000)], tax: Uk("NT"))), l => l.Code == "PAYE");

    [Fact]
    public void K_code_adds_to_taxable_pay_within_the_overriding_limit()
    {
        // 1,000 + 1,009 / 12 = 1,084.08 taxable at 20%.
        Assert.Equal(216.81m, RuleContext.Line(_rule.CalculateStatutory(RuleContext.Build("GB", [(Basic, 1000)], tax: Uk("K100"))), "PAYE"));
        // A large K code is held to half of the period's pay.
        Assert.Equal(500m, RuleContext.Line(_rule.CalculateStatutory(RuleContext.Build("GB", [(Basic, 1000)], tax: Uk("K9999"))), "PAYE"));
    }

    [Fact]
    public void Month_1_code_ignores_pay_and_tax_to_date()
    {
        // (3,000 − 12,579 / 12) × 20% = 390.35, even with history in the year.
        var lines = _rule.CalculateStatutory(RuleContext.Build("GB", [(Basic, 3000)], monthIndex: 6, ytdTaxable: 15000, ytdTax: 2000, tax: Uk("1257L M1")));
        Assert.Equal(390.35m, RuleContext.Line(lines, "PAYE"));
    }

    [Fact]
    public void Student_and_postgraduate_loans_are_deducted_above_their_thresholds()
    {
        var lines = _rule.CalculateStatutory(RuleContext.Build("GB", [(Basic, 3000)], tax: Uk(null, "2", "PG")));
        Assert.Equal(49m, RuleContext.Line(lines, "SL"));   // (3,000 − 29,385 / 12) × 9%, whole pounds
        Assert.Equal(75m, RuleContext.Line(lines, "PGL"));  // (3,000 − 21,000 / 12) × 6%
    }

    [Fact]
    public void Profile_rejects_unknown_codes_and_plans()
    {
        var p = EmployeeTaxProfile.Create(Guid.NewGuid(), Guid.NewGuid(), 2026);
        Assert.ThrowsAny<DomainException>(() => p.SetUk("ABC", null));
        Assert.ThrowsAny<DomainException>(() => p.SetUk("1257L", ["3"]));
        p.SetUk("1257l", ["pg", "2"]);
        Assert.Equal("1257L", p.UkTaxCode);
        Assert.Equal("PG,2", p.UkStudentLoanPlans);
    }
}

public class UsW4Tests
{
    private readonly UsPayrollRule _rule = new();
    private static readonly PayComponent Basic = RuleContext.Component("BASIC");

    [Fact]
    public void Married_jointly_with_dependents_and_extra_withholding()
    {
        // (120,000 − 32,200) = 87,800: 2,480 + 63,000 × 12% = 10,040; less 2,000 credit = 8,040 / 12 = 670; plus 50 extra.
        var tax = EmployeeTaxData.Default with { UsFilingStatus = UsFilingStatus.MarriedJointly, UsDependentsCredit = 2000, UsExtraWithholding = 50 };
        Assert.Equal(720m, RuleContext.Line(_rule.CalculateStatutory(RuleContext.Build("US", [(Basic, 10000)], tax: tax)), "FIT"));
    }

    [Fact]
    public void Head_of_household_uses_its_own_deduction_and_brackets()
    {
        // 60,000 − 24,150 = 35,850: 1,770 + 18,150 × 12% = 3,948 / 12 = 329.
        var tax = EmployeeTaxData.Default with { UsFilingStatus = UsFilingStatus.HeadOfHousehold };
        Assert.Equal(329m, RuleContext.Line(_rule.CalculateStatutory(RuleContext.Build("US", [(Basic, 5000)], tax: tax)), "FIT"));
    }
}

public class IndiaRegimeTests
{
    private readonly IndiaPayrollRule _rule = new();
    private static readonly PayComponent Basic = RuleContext.Component("BASIC");
    private static readonly PayComponent Hra = RuleContext.Component("HRA");

    [Fact]
    public void New_regime_is_the_default()
    {
        // 16,80,000 − 75,000 = 16,05,000: 20,000 + 40,000 + 60,000 + 1,000 = 1,21,000 + 4% cess = 1,25,840 / 12.
        var lines = _rule.CalculateStatutory(RuleContext.Build("IN", [(Basic, 100000), (Hra, 40000)]));
        Assert.Equal(10487m, RuleContext.Line(lines, "TDS"));
    }

    [Fact]
    public void Old_regime_applies_declarations_within_caps_and_the_hra_exemption()
    {
        // Deductions: 80C 1,50,000 (capped) + 80D 25,000 + HRA min(4,80,000; 3,00,000 − 1,20,000; 6,00,000) = 1,80,000 → 3,55,000.
        // Taxable 16,80,000 − 50,000 − 3,55,000 = 12,75,000: 12,500 + 1,00,000 + 82,500 = 1,95,000 + 4% = 2,02,800 / 12 = 16,900.
        var declared = new Dictionary<string, decimal> { ["80C"] = 200000, ["80D"] = 25000, ["RENT"] = 300000, ["METRO"] = 1 };
        var tax = EmployeeTaxData.Default with { IndiaRegime = IndiaTaxRegime.Old, IndiaDeclarations = declared };
        var lines = _rule.CalculateStatutory(RuleContext.Build("IN", [(Basic, 100000), (Hra, 40000)], tax: tax));
        Assert.Equal(16900m, RuleContext.Line(lines, "TDS"));
        Assert.Contains("old regime", lines.Single(l => l.Code == "TDS").Note);
    }

    [Fact]
    public void Old_regime_rebate_clears_tax_up_to_5_lakh()
        => Assert.Equal(0m, IndiaPayrollRule.OldRegimeTax(500000m + 50000m, 0));

    [Fact]
    public void Declarations_count_once_submitted_and_reset_to_draft_on_edit()
    {
        var p = EmployeeTaxProfile.Create(Guid.NewGuid(), Guid.NewGuid(), 2026);
        p.SetIndia(IndiaTaxRegime.Old, new Dictionary<string, decimal> { ["80C"] = 150000 });
        Assert.Empty(p.ToTaxData(useSubmittedDeclarations: true).IndiaDeclarations);
        p.SubmitDeclaration(DateTime.UtcNow);
        Assert.Empty(p.ToTaxData(useSubmittedDeclarations: false).IndiaDeclarations);
        Assert.Equal(150000m, p.ToTaxData(useSubmittedDeclarations: true).IndiaDeclarations["80C"]);
        p.Review(true, null, DateTime.UtcNow);
        Assert.Equal(TaxDeclarationStatus.Verified, p.DeclarationStatus);
        p.SetIndia(IndiaTaxRegime.Old, new Dictionary<string, decimal> { ["80C"] = 100000 });
        Assert.Equal(TaxDeclarationStatus.Draft, p.DeclarationStatus);
        Assert.ThrowsAny<DomainException>(() => p.SetIndia(IndiaTaxRegime.Old, new Dictionary<string, decimal> { ["99Z"] = 1 }));
    }
}
