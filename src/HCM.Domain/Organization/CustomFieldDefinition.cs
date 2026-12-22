using HCM.Domain.Common;

namespace HCM.Domain.Organization;

public enum CustomFieldType { Text = 0, TextArea = 1, Number = 2, Decimal = 3, Date = 4, Boolean = 5, Lookup = 6, MultiSelect = 7, File = 8, Email = 9, Phone = 10 }

public sealed record CustomFieldOption(string Value, LocalizedText Label);

/// <summary>Tenant-defined field attached to an entity type. Values are stored as JSON on the owning entity.</summary>
public sealed class CustomFieldDefinition : TenantEntity, IAggregateRoot, IAppliesTo
{
    private CustomFieldDefinition() { }

    public string EntityType { get; private set; } = default!;
    public string Key { get; private set; } = default!;
    public LocalizedText Label { get; private set; } = new();
    public CustomFieldType FieldType { get; private set; }
    public string? Section { get; private set; }
    public bool IsRequired { get; private set; }
    public bool IsSensitive { get; private set; }
    public int Order { get; private set; }
    public string? LookupTypeCode { get; private set; }
    public List<CustomFieldOption> Options { get; private set; } = [];
    public string? ValidationRegex { get; private set; }
    public List<string> CountryCodes { get; private set; } = [];
    public List<Guid> LegalEntityIds { get; private set; } = [];
    public List<Guid> RegionIds { get; private set; } = [];

    /// <summary>Limits the field to companies and regions (countries are set with the field itself).</summary>
    public void SetAppliesTo(IEnumerable<Guid>? legalEntities, IEnumerable<Guid>? regions)
    {
        LegalEntityIds = legalEntities?.Distinct().ToList() ?? [];
        RegionIds = regions?.Distinct().ToList() ?? [];
    }
    public bool IsActive { get; private set; } = true;

    public static CustomFieldDefinition Create(Guid tenantId, string entityType, string key, LocalizedText label, CustomFieldType type,
        bool required = false, int order = 0, string? section = null, string? lookupTypeCode = null,
        IEnumerable<CustomFieldOption>? options = null, string? regex = null, IEnumerable<string>? countryCodes = null, bool sensitive = false)
    {
        var normalizedKey = Guard.NotEmpty(key, nameof(key), 64);
        Rule.Ensure(normalizedKey.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'), "invalid_key", "Field key may only contain letters, digits and underscores.");
        Rule.Ensure(type is not (CustomFieldType.Lookup) || lookupTypeCode is not null || options?.Any() == true,
            "lookup_source", "Lookup fields need a lookup type or options.");
        return new CustomFieldDefinition
        {
            TenantId = tenantId, EntityType = Guard.NotEmpty(entityType, nameof(entityType), 100), Key = normalizedKey,
            Label = label, FieldType = type, IsRequired = required, Order = order, Section = section,
            LookupTypeCode = lookupTypeCode, Options = options?.ToList() ?? [], ValidationRegex = regex,
            CountryCodes = countryCodes?.Select(c => c.ToUpperInvariant()).ToList() ?? [], IsSensitive = sensitive
        };
    }

    public void Update(LocalizedText label, bool required, int order, string? section, IEnumerable<CustomFieldOption> options,
        string? regex, IEnumerable<string> countryCodes, bool sensitive, bool isActive)
    {
        Label = label;
        IsRequired = required;
        Order = order;
        Section = section;
        Options = options.ToList();
        ValidationRegex = regex;
        CountryCodes = countryCodes.Select(c => c.ToUpperInvariant()).ToList();
        IsSensitive = sensitive;
        IsActive = isActive;
    }

    public bool AppliesToCountry(string? countryCode) =>
        CountryCodes.Count == 0 || (countryCode is not null && CountryCodes.Contains(countryCode, StringComparer.OrdinalIgnoreCase));
}
