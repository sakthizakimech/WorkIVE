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
        ? ReadBands(v)
        : fallback;

    public bool Bool(string name, bool fallback) => TryGet(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    public string? String(string name, string? fallback) => TryGet(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : fallback;

    public DateOnly? Date(string name, DateOnly? fallback) => TryGet(name, out var v) && v.ValueKind == JsonValueKind.String && DateOnly.TryParse(v.GetString(), out var d) ? d : fallback;

    /// <summary>Progressive bands per key (e.g. per state): <c>{ "CA": [{ "upTo": n, "rate": r }, …] }</c>.</summary>
    public Dictionary<string, (decimal UpTo, decimal Rate)[]> BandMap(string name, Dictionary<string, (decimal UpTo, decimal Rate)[]> fallback) =>
        TryGet(name, out var v) && v.ValueKind == JsonValueKind.Object
            ? v.EnumerateObject().ToDictionary(o => o.Name, o => ReadBands(o.Value), StringComparer.OrdinalIgnoreCase)
            : fallback;

    /// <summary>Objects of numbers per key, e.g. <c>{ "MH": { "employee": 25, "employer": 75 } }</c>; arrays of numbers are read as lists.</summary>
    public Dictionary<string, Dictionary<string, decimal[]>> Table(string name, Dictionary<string, Dictionary<string, decimal[]>> fallback) =>
        TryGet(name, out var v) && v.ValueKind == JsonValueKind.Object
            ? v.EnumerateObject().Where(o => o.Value.ValueKind == JsonValueKind.Object).ToDictionary(o => o.Name,
                o => o.Value.EnumerateObject().ToDictionary(p => p.Name,
                    p => p.Value.ValueKind == JsonValueKind.Array ? p.Value.EnumerateArray().Select(x => x.GetDecimal()).ToArray()
                        : p.Value.TryGetDecimal(out var d) ? [d] : [], StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase)
            : fallback;

    private static (decimal UpTo, decimal Rate)[] ReadBands(JsonElement v) => v.ValueKind == JsonValueKind.Array
        ? v.EnumerateArray().Select(e => (e.TryGetProperty("upTo", out var u) && u.TryGetDecimal(out var up) ? up : decimal.MaxValue,
            e.TryGetProperty("rate", out var r) ? r.GetDecimal() : e.GetProperty("amount").GetDecimal())).ToArray()
        : [];

    /// <summary>Amount for the band <paramref name="amount"/> falls in (flat amounts per band, not progressive).</summary>
    public static decimal BandValue(decimal amount, IReadOnlyList<(decimal UpTo, decimal Value)> bands) =>
        bands.FirstOrDefault(b => amount <= b.UpTo, bands.Count > 0 ? bands[^1] : (0, 0)).Value;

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
