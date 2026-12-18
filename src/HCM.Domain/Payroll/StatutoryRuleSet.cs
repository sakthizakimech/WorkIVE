using System.Text.Json;
using System.Text.Json.Nodes;
using HCM.Domain.Common;

namespace HCM.Domain.Payroll;

/// <summary>
/// A dated set of statutory parameters (rates, caps, bands) for a country, or for one company in it, layered over the country's own
/// <c>StatutoryRulesJson</c>. The set in force on a date is the latest one effective on or before it; a company's set overrides the
/// country's key by key. A change of rates is entered ahead of time as a new set and is picked up by the first period it covers.
/// </summary>
public sealed class StatutoryRuleSet : TenantEntity, IAggregateRoot
{
    private StatutoryRuleSet() { }

    public string CountryCode { get; private set; } = default!;
    /// <summary>Null: the whole country; otherwise only this company.</summary>
    public Guid? LegalEntityId { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public string Json { get; private set; } = "{}";
    public string? Notes { get; private set; }

    public static StatutoryRuleSet Create(Guid tenantId, string countryCode, Guid? legalEntityId, DateOnly effectiveFrom, string json, string? notes) => new()
    {
        TenantId = tenantId, CountryCode = Guard.NotEmpty(countryCode, nameof(countryCode), 2).ToUpperInvariant(), LegalEntityId = legalEntityId,
        EffectiveFrom = effectiveFrom, Json = Validate(json), Notes = notes?.Trim()
    };

    public void Update(DateOnly effectiveFrom, string json, string? notes)
    {
        EffectiveFrom = effectiveFrom;
        Json = Validate(json);
        Notes = notes?.Trim();
    }

    private static string Validate(string json)
    {
        try
        {
            if (JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) is not JsonObject o) throw new DomainException("Statutory parameters must be a JSON object.");
            return o.ToJsonString();
        }
        catch (JsonException ex) { throw new DomainException($"Statutory parameters are not valid JSON: {ex.Message}"); }
    }

    /// <summary>
    /// The parameters in force on <paramref name="date"/>: the country's base JSON, then the latest country-wide set, then the latest set of
    /// the company, each overriding the previous key by key (nested objects are merged too).
    /// </summary>
    public static string Resolve(string? countryJson, IEnumerable<StatutoryRuleSet> sets, string countryCode, Guid? legalEntityId, DateOnly date)
    {
        var merged = Parse(countryJson);
        var applicable = sets.Where(s => string.Equals(s.CountryCode, countryCode, StringComparison.OrdinalIgnoreCase) && s.EffectiveFrom <= date).ToList();
        var country = applicable.Where(s => s.LegalEntityId is null).MaxBy(s => s.EffectiveFrom);
        var company = legalEntityId is null ? null : applicable.Where(s => s.LegalEntityId == legalEntityId).MaxBy(s => s.EffectiveFrom);
        if (country is not null) Merge(merged, Parse(country.Json));
        if (company is not null) Merge(merged, Parse(company.Json));
        return merged.ToJsonString();
    }

    private static JsonObject Parse(string? json)
    {
        try { return JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject ?? []; }
        catch (JsonException) { return []; }
    }

    private static void Merge(JsonObject target, JsonObject source)
    {
        foreach (var (key, value) in source.ToList())
        {
            if (value is JsonObject child && target[key] is JsonObject existing) Merge(existing, child);
            else target[key] = value?.DeepClone();
        }
    }
}
