using System.Text.Json;
using System.Text.RegularExpressions;
using HCM.Domain.Common;

namespace HCM.Domain.Payroll;

public enum IndiaTaxRegime { New = 0, Old = 1 }
public enum UsFilingStatus { Single = 0, MarriedJointly = 1, HeadOfHousehold = 2 }
public enum TaxDeclarationStatus { Draft = 0, Submitted = 1, Verified = 2, Rejected = 3 }

/// <summary>Sections of an Indian investment declaration (old regime), with their annual caps.</summary>
public static class IndiaDeclarationSections
{
    public const string Section80C = "80C";                 // PPF, ELSS, life insurance, tuition fees, principal on home loan …
    public const string Section80CCD1B = "80CCD1B";         // additional NPS
    public const string Section80D = "80D";                 // health insurance (self, family and parents)
    public const string Section80E = "80E";                 // education loan interest (no cap)
    public const string Section80G = "80G";                 // donations (qualifying amount)
    public const string HomeLoanInterest = "24B";           // interest on a self-occupied home loan
    public const string RentPaid = "RENT";                  // annual rent, for the HRA exemption
    public const string MetroCity = "METRO";                // 1 when the rented home is in a metro city (50% of basic instead of 40%)

    public static readonly IReadOnlyDictionary<string, decimal> Caps = new Dictionary<string, decimal>
    {
        [Section80C] = 150000m, [Section80CCD1B] = 50000m, [Section80D] = 100000m, [HomeLoanInterest] = 200000m
    };

    public static readonly IReadOnlyCollection<string> All = [Section80C, Section80CCD1B, Section80D, Section80E, Section80G, HomeLoanInterest, RentPaid, MetroCity];
}

/// <summary>
/// An employee's tax situation for one tax year, used by the country payroll rules: the UK tax code and student loans,
/// the Indian tax regime and investment declarations, and the US W-4 elections. Countries without these ignore the profile.
/// </summary>
public sealed partial class EmployeeTaxProfile : TenantEntity, IAggregateRoot
{
    private EmployeeTaxProfile() { }

    public Guid EmployeeId { get; private set; }
    /// <summary>Calendar year in which the tax year starts (2026 for the UK and Indian year April 2026 – March 2027).</summary>
    public int TaxYear { get; private set; }

    public string? UkTaxCode { get; private set; }
    /// <summary>Comma-separated plans: 1, 2, 4, 5, PG.</summary>
    public string? UkStudentLoanPlans { get; private set; }

    public IndiaTaxRegime IndiaRegime { get; private set; }
    public string IndiaDeclarationsJson { get; private set; } = "{}";
    public TaxDeclarationStatus DeclarationStatus { get; private set; }
    public string? ReviewNote { get; private set; }
    public DateTime? SubmittedAt { get; private set; }
    public DateTime? ReviewedAt { get; private set; }

    public UsFilingStatus UsFilingStatus { get; private set; }
    /// <summary>W-4 step 3: annual credit for dependents.</summary>
    public decimal UsDependentsCredit { get; private set; }
    /// <summary>W-4 step 4(a): other annual income.</summary>
    public decimal UsOtherIncome { get; private set; }
    /// <summary>W-4 step 4(b): annual deductions beyond the standard deduction.</summary>
    public decimal UsDeductions { get; private set; }
    /// <summary>W-4 step 4(c): extra withholding per pay period.</summary>
    public decimal UsExtraWithholding { get; private set; }

    public static EmployeeTaxProfile Create(Guid tenantId, Guid employeeId, int taxYear)
    {
        Rule.Ensure(taxYear is >= 2000 and <= 2100, "invalid_tax_year", "Tax year is out of range.");
        return new EmployeeTaxProfile { TenantId = tenantId, EmployeeId = employeeId, TaxYear = taxYear };
    }

    public void SetUk(string? taxCode, IEnumerable<string>? studentLoanPlans)
    {
        var code = string.IsNullOrWhiteSpace(taxCode) ? null : taxCode.Trim().ToUpperInvariant().Replace(" ", "");
        Rule.Ensure(code is null || UkTaxCodes.Parse(code) is not null, "invalid_tax_code", $"'{taxCode}' is not a recognised UK tax code.");
        var plans = (studentLoanPlans ?? []).Select(p => p.Trim().ToUpperInvariant()).Where(p => p.Length > 0).Distinct().ToList();
        Rule.Ensure(plans.All(p => p is "1" or "2" or "4" or "5" or "PG"), "invalid_student_loan", "Student loan plans are 1, 2, 4, 5 and PG.");
        UkTaxCode = code;
        UkStudentLoanPlans = plans.Count == 0 ? null : string.Join(',', plans);
    }

    public void SetUs(UsFilingStatus status, decimal dependentsCredit, decimal otherIncome, decimal deductions, decimal extraWithholding)
    {
        Rule.Ensure(dependentsCredit >= 0 && otherIncome >= 0 && deductions >= 0 && extraWithholding >= 0, "invalid_w4", "W-4 amounts cannot be negative.");
        UsFilingStatus = status;
        UsDependentsCredit = dependentsCredit;
        UsOtherIncome = otherIncome;
        UsDeductions = deductions;
        UsExtraWithholding = extraWithholding;
    }

    /// <summary>Employee edits the Indian regime and declaration; a verified declaration goes back to draft.</summary>
    public void SetIndia(IndiaTaxRegime regime, IReadOnlyDictionary<string, decimal> declarations)
    {
        Rule.Ensure(declarations.Keys.All(k => IndiaDeclarationSections.All.Contains(k)), "invalid_section", "Unknown declaration section.");
        Rule.Ensure(declarations.Values.All(v => v >= 0), "invalid_amount", "Declared amounts cannot be negative.");
        IndiaRegime = regime;
        IndiaDeclarationsJson = JsonSerializer.Serialize(declarations.Where(d => d.Value > 0).ToDictionary(d => d.Key, d => d.Value));
        if (DeclarationStatus is TaxDeclarationStatus.Verified or TaxDeclarationStatus.Rejected) DeclarationStatus = TaxDeclarationStatus.Draft;
    }

    public void SubmitDeclaration(DateTime now)
    {
        DeclarationStatus = TaxDeclarationStatus.Submitted;
        SubmittedAt = now;
        ReviewNote = null;
    }

    public void Review(bool verified, string? note, DateTime now)
    {
        Rule.Ensure(DeclarationStatus == TaxDeclarationStatus.Submitted, "not_submitted", "Only a submitted declaration can be reviewed.");
        Rule.Ensure(verified || !string.IsNullOrWhiteSpace(note), "note_required", "Say why the declaration is rejected.");
        DeclarationStatus = verified ? TaxDeclarationStatus.Verified : TaxDeclarationStatus.Rejected;
        ReviewNote = note;
        ReviewedAt = now;
    }

    public IReadOnlyDictionary<string, decimal> IndiaDeclarations()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, decimal>>(IndiaDeclarationsJson) ?? []; }
        catch (JsonException) { return new Dictionary<string, decimal>(); }
    }

    /// <summary>The data the payroll rules read. Declarations count only once verified (or submitted, when the setting allows).</summary>
    public EmployeeTaxData ToTaxData(bool useSubmittedDeclarations = true) => new(
        UkTaxCode, UkStudentLoanPlans?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [],
        IndiaRegime,
        DeclarationStatus == TaxDeclarationStatus.Verified || (useSubmittedDeclarations && DeclarationStatus == TaxDeclarationStatus.Submitted)
            ? IndiaDeclarations() : new Dictionary<string, decimal>(),
        UsFilingStatus, UsDependentsCredit, UsOtherIncome, UsDeductions, UsExtraWithholding);
}

/// <summary>Per-employee tax inputs passed to the country rules. <see cref="Default"/> is used when an employee has no profile.</summary>
public sealed record EmployeeTaxData(
    string? UkTaxCode,
    IReadOnlyList<string> UkStudentLoanPlans,
    IndiaTaxRegime IndiaRegime,
    IReadOnlyDictionary<string, decimal> IndiaDeclarations,
    UsFilingStatus UsFilingStatus,
    decimal UsDependentsCredit,
    decimal UsOtherIncome,
    decimal UsDeductions,
    decimal UsExtraWithholding)
{
    public static readonly EmployeeTaxData Default = new(null, [], IndiaTaxRegime.New, new Dictionary<string, decimal>(), UsFilingStatus.Single, 0, 0, 0, 0);
}

/// <summary>A parsed UK tax code.</summary>
/// <param name="Allowance">Annual tax-free allowance (negative for K codes).</param>
/// <param name="FlatRate">BR, D0, D1, D2: all pay taxed at one rate.</param>
/// <param name="NoTax">NT: no tax.</param>
/// <param name="NonCumulative">W1, M1 or X suffix: each period on its own.</param>
/// <param name="Scottish">S prefix: Scottish rates and bands.</param>
/// <param name="Welsh">C prefix: Welsh rates (the same as England unless set otherwise).</param>
public sealed record UkTaxCode(string Code, decimal Allowance, decimal? FlatRate, bool NoTax, bool NonCumulative, bool Scottish, bool Welsh);

public static partial class UkTaxCodes
{
    [GeneratedRegex(@"^(?<nation>[SC])?(?<body>K\d{1,6}|\d{1,6}[LMNT]|BR|D0|D1|D2|D3|NT|0T)(?<basis>W1|M1|X)?$")]
    private static partial Regex Pattern();

    /// <summary>Scottish flat-rate codes: SBR basic, SD0 intermediate, SD1 higher, SD2 advanced, SD3 top.</summary>
    public static readonly IReadOnlyDictionary<string, decimal> ScottishFlatRates = new Dictionary<string, decimal>
    {
        ["BR"] = 0.20m, ["D0"] = 0.21m, ["D1"] = 0.42m, ["D2"] = 0.45m, ["D3"] = 0.48m
    };

    /// <summary>Parses a code such as 1257L, S1257L, K475, BR, D0, NT or 1257L M1; null when it is not a valid code.</summary>
    public static UkTaxCode? Parse(string? code, decimal higherRate = 0.40m, decimal additionalRate = 0.45m, decimal basicRate = 0.20m,
        IReadOnlyDictionary<string, decimal>? scottishFlatRates = null)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var m = Pattern().Match(code.Trim().ToUpperInvariant().Replace(" ", ""));
        if (!m.Success) return null;
        var body = m.Groups["body"].Value;
        var nonCumulative = m.Groups["basis"].Success;
        var scottish = m.Groups["nation"].Value == "S";
        var welsh = m.Groups["nation"].Value == "C";
        var norm = m.Value;
        if (scottish && (scottishFlatRates ?? ScottishFlatRates).TryGetValue(body, out var sRate))
            return new UkTaxCode(norm, 0, sRate, false, nonCumulative, true, false);
        return body switch
        {
            "BR" => new UkTaxCode(norm, 0, basicRate, false, nonCumulative, scottish, welsh),
            "D0" => new UkTaxCode(norm, 0, higherRate, false, nonCumulative, scottish, welsh),
            "D1" => new UkTaxCode(norm, 0, additionalRate, false, nonCumulative, scottish, welsh),
            "D2" or "D3" => new UkTaxCode(norm, 0, additionalRate, false, nonCumulative, scottish, welsh),
            "NT" => new UkTaxCode(norm, 0, null, true, nonCumulative, scottish, welsh),
            "0T" => new UkTaxCode(norm, 0, null, false, nonCumulative, scottish, welsh),
            _ when body[0] == 'K' => new UkTaxCode(norm, -(decimal.Parse(body[1..]) * 10m + 9m), null, false, nonCumulative, scottish, welsh),
            _ => new UkTaxCode(norm, decimal.Parse(body[..^1]) * 10m + 9m, null, false, nonCumulative, scottish, welsh)
        };
    }
}
