using System.Text.Json;

namespace HCM.Domain.Payroll;

/// <summary>Reads overridable statutory parameters from a country's <c>StatutoryRulesJson</c>, falling back to built-in defaults.</summary>
internal sealed class StatutorySettings : IDisposable
{
    private readonly JsonDocument? _doc;

    private StatutorySettings(string json) => _doc = string.IsNullOrWhiteSpace(json) ? null : JsonDocument.Parse(json);

    public static StatutorySettings Parse(string json) => new(json);

    private bool TryGet(string name, out JsonElement value)
    {
        value = default;
        return _doc is not null && _doc.RootElement.ValueKind == JsonValueKind.Object && _doc.RootElement.TryGetProperty(name, out value);
    }

    public decimal Decimal(string name, decimal fallback) => TryGet(name, out var v) && v.TryGetDecimal(out var d) ? d : fallback;

    public string[] Strings(string name, string[] fallback) => TryGet(name, out var v) && v.ValueKind == JsonValueKind.Array
        ? v.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray()
        : fallback;

    public Dictionary<string, decimal> Map(string name, Dictionary<string, decimal> fallback) => TryGet(name, out var v) && v.ValueKind == JsonValueKind.Object
        ? v.EnumerateObject().ToDictionary(o => o.Name, o => o.Value.GetDecimal(), StringComparer.OrdinalIgnoreCase)
        : fallback;

    /// <summary>Progressive bands: an array of <c>{ "upTo": n, "rate": r }</c>, last band open-ended.</summary>
    public (decimal UpTo, decimal Rate)[] Bands(string name, (decimal UpTo, decimal Rate)[] fallback) => TryGet(name, out var v) && v.ValueKind == JsonValueKind.Array
        ? v.EnumerateArray().Select(e => (e.TryGetProperty("upTo", out var u) && u.TryGetDecimal(out var up) ? up : decimal.MaxValue, e.GetProperty("rate").GetDecimal())).ToArray()
        : fallback;

    public void Dispose() => _doc?.Dispose();

    /// <summary>Tax on <paramref name="amount"/> over progressive bands.</summary>
    public static decimal Progressive(decimal amount, IReadOnlyList<(decimal UpTo, decimal Rate)> bands)
    {
        decimal tax = 0, lower = 0;
        foreach (var (upTo, rate) in bands)
        {
            if (amount <= lower) break;
            tax += (Math.Min(amount, upTo) - lower) * rate;
            lower = upTo;
        }
        return tax;
    }

    public static decimal Money(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
