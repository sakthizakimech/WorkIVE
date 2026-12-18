using System.Text.Json;

namespace HCM.Domain.Payroll;

/// <summary>
/// GCC unified pension extension: a national of another GCC state working in this one stays in the home country's pension scheme; the
/// employer deducts and pays contributions at the home scheme's rates, through the host country's pension authority.
/// Rates per home country come from the statutory key <c>gccExtension</c>, e.g.
/// <c>{ "SA": { "employeeRate": 0.09, "employerRate": 0.09, "salaryCap": 45000 } }</c>; the built-in defaults are indicative and should
/// be confirmed against each authority's current circular.
/// </summary>
public static class GccPensionExtension
{
    public static readonly string[] Members = ["AE", "SA", "KW", "BH", "OM", "QA"];

    private static readonly Dictionary<string, (decimal Employee, decimal Employer)> Defaults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AE"] = (0.11m, 0.15m),
        ["SA"] = (0.09m, 0.09m),
        ["KW"] = (0.105m, 0.115m),
        ["BH"] = (0.07m, 0.12m),
        ["OM"] = (0.07m, 0.105m),
        ["QA"] = (0.07m, 0.14m)
    };

    /// <summary>Contribution lines for a GCC national of another member state, or none.</summary>
    public static IReadOnlyList<StatutoryLine> Lines(string hostCountry, string? nationality, decimal contributionWage, decimal defaultCap, string statutoryJson)
    {
        if (nationality is null || contributionWage <= 0) return [];
        var home = nationality.ToUpperInvariant();
        if (home == hostCountry.ToUpperInvariant() || !Members.Contains(home)) return [];

        var (ee, er) = Defaults[home];
        var cap = defaultCap;
        var enabled = true;
        if (!string.IsNullOrWhiteSpace(statutoryJson))
        {
            using var doc = JsonDocument.Parse(statutoryJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("gccExtension", out var ext) && ext.ValueKind == JsonValueKind.Object)
            {
                if (ext.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.False) enabled = false;
                if (ext.TryGetProperty(home, out var r) && r.ValueKind == JsonValueKind.Object)
                {
                    decimal Get(string name, decimal fallback) => r.TryGetProperty(name, out var v) && v.TryGetDecimal(out var d) ? d : fallback;
                    ee = Get("employeeRate", ee); er = Get("employerRate", er); cap = Get("salaryCap", cap);
                }
            }
        }
        if (!enabled) return [];
        var wage = Math.Min(contributionWage, cap);
        var note = $"GCC extension: {home} scheme, wage {wage:N2}";
        return
        [
            new StatutoryLine("GCC_PENSION_EE", $"GCC pension extension – {home} (Employee)", PayComponentType.Deduction, Math.Round(wage * ee, 2, MidpointRounding.AwayFromZero), note),
            new StatutoryLine("GCC_PENSION_ER", $"GCC pension extension – {home} (Employer)", PayComponentType.EmployerContribution, Math.Round(wage * er, 2, MidpointRounding.AwayFromZero), note)
        ];
    }
}
