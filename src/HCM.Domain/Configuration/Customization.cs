using HCM.Domain.Common;

namespace HCM.Domain.Configuration;

/// <summary>Navigation item. System defaults have TenantId null; tenants override by Key.</summary>
public sealed class MenuItem : TenantOptionalEntity, IAggregateRoot
{
    private MenuItem() { }
    public string Key { get; private set; } = default!;
    public string? ParentKey { get; private set; }
    public LocalizedText Label { get; private set; } = new();
    public string Icon { get; private set; } = "pi pi-circle";
    public string? AccentColor { get; private set; }
    public string? Route { get; private set; }
    public int Order { get; private set; }
    public string? RequiredPermission { get; private set; }
    public string? RequiredModule { get; private set; }
    public List<string> CountryCodes { get; private set; } = [];
    public bool IsVisible { get; private set; } = true;
    public bool ShowInMobileTabBar { get; private set; }
    public bool IsGroup { get; private set; }

    public static MenuItem Create(Guid? tenantId, string key, string? parentKey, LocalizedText label, string icon, string? route, int order,
        string? permission, string? module, string? accent = null, bool isGroup = false, bool mobileTab = false) =>
        new()
        {
            TenantId = tenantId, Key = Guard.NotEmpty(key, nameof(key), 100), ParentKey = parentKey, Label = label, Icon = icon, Route = route, Order = order,
            RequiredPermission = permission, RequiredModule = module, AccentColor = accent, IsGroup = isGroup, ShowInMobileTabBar = mobileTab
        };

    public void Update(string? parentKey, LocalizedText label, string icon, string? accent, string? route, int order, string? permission,
        string? module, IEnumerable<string> countries, bool visible, bool mobileTab)
    {
        Rule.Ensure(parentKey != Key, "self_parent", "A menu item cannot be its own parent.");
        ParentKey = parentKey; Label = label; Icon = icon; AccentColor = accent; Route = route; Order = order; RequiredPermission = permission;
        RequiredModule = module; CountryCodes = countries.ToList(); IsVisible = visible; ShowInMobileTabBar = mobileTab;
    }

    public MenuItem CloneForTenant(Guid tenantId)
    {
        var clone = Create(tenantId, Key, ParentKey, Label, Icon, Route, Order, RequiredPermission, RequiredModule, AccentColor, IsGroup, ShowInMobileTabBar);
        clone.CountryCodes = CountryCodes.ToList();
        clone.IsVisible = IsVisible;
        return clone;
    }
}

/// <summary>Form builder layout for an entity type, optionally per country/role. Schema is a JSON form definition.</summary>
public sealed class FormLayout : TenantOptionalEntity, IAggregateRoot
{
    private FormLayout() { }
    public string EntityType { get; private set; } = default!;
    public string? CountryCode { get; private set; }
    public string? Role { get; private set; }
    public string SchemaJson { get; private set; } = "{}";
    public int Version { get; private set; } = 1;
    public bool IsActive { get; private set; } = true;

    public static FormLayout Create(Guid? tenantId, string entityType, string schemaJson, string? countryCode = null, string? role = null) =>
        new() { TenantId = tenantId, EntityType = Guard.NotEmpty(entityType, nameof(entityType), 100), SchemaJson = schemaJson, CountryCode = countryCode, Role = role };

    public void UpdateSchema(string schemaJson) { SchemaJson = Guard.NotEmpty(schemaJson, nameof(schemaJson), int.MaxValue); Version++; }
    public void SetActive(bool active) => IsActive = active;
}

/// <summary>Saved list view: columns, filters and sort. OwnerUserId null = shared view.</summary>
public sealed class ListView : TenantEntity, IAggregateRoot
{
    private ListView() { }
    public string EntityType { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public Guid? OwnerUserId { get; private set; }
    public string ColumnsJson { get; private set; } = "[]";
    public string FiltersJson { get; private set; } = "[]";
    public string? SortJson { get; private set; }
    public bool IsDefault { get; private set; }

    public static ListView Create(Guid tenantId, string entityType, string name, Guid? ownerUserId, string columns, string filters, string? sort, bool isDefault) =>
        new() { TenantId = tenantId, EntityType = entityType, Name = Guard.NotEmpty(name, nameof(name), 100), OwnerUserId = ownerUserId, ColumnsJson = columns, FiltersJson = filters, SortJson = sort, IsDefault = isDefault };

    public void Update(string name, string columns, string filters, string? sort, bool isDefault)
    {
        Name = Guard.NotEmpty(name, nameof(name), 100); ColumnsJson = columns; FiltersJson = filters; SortJson = sort; IsDefault = isDefault;
    }
    public bool IsShared => OwnerUserId is null;
}

public sealed class LookupType : TenantOptionalEntity, IAggregateRoot
{
    private readonly List<LookupValue> _values = [];
    private LookupType() { }
    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public bool IsSystem { get; private set; }
    public IReadOnlyCollection<LookupValue> Values => _values.OrderBy(v => v.Order).ToList().AsReadOnly();

    public static LookupType Create(Guid? tenantId, string code, LocalizedText name, bool isSystem = false) =>
        new() { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 50).ToUpperInvariant(), Name = name, IsSystem = isSystem };

    public void Rename(LocalizedText name) => Name = name;

    public LookupValue AddValue(string code, LocalizedText label, int? order = null, string? parentCode = null, string? metadataJson = null)
    {
        var normalized = Guard.NotEmpty(code, nameof(code), 50).ToUpperInvariant();
        Rule.Ensure(_values.All(v => v.Code != normalized), "duplicate_value", $"Value '{normalized}' already exists.");
        var value = new LookupValue(TenantId, normalized, label, order ?? _values.Count + 1, parentCode, metadataJson);
        _values.Add(value);
        return value;
    }

    public void UpdateValue(Guid valueId, LocalizedText label, int order, bool isActive, string? metadataJson)
    {
        var v = _values.FirstOrDefault(x => x.Id == valueId) ?? throw new NotFoundException("LookupValue", valueId);
        v.Update(label, order, isActive, metadataJson);
    }

    public void RemoveValue(Guid valueId) => _values.RemoveAll(v => v.Id == valueId);
}

public sealed class LookupValue : TenantOptionalEntity
{
    private LookupValue() { }
    internal LookupValue(Guid? tenantId, string code, LocalizedText label, int order, string? parentCode, string? metadataJson)
    {
        TenantId = tenantId; Code = code; Label = label; Order = order; ParentCode = parentCode; MetadataJson = metadataJson;
    }
    public Guid LookupTypeId { get; private set; }
    public string Code { get; private set; } = default!;
    public LocalizedText Label { get; private set; } = new();
    public int Order { get; private set; }
    public string? ParentCode { get; private set; }
    public string? MetadataJson { get; private set; }
    public bool IsActive { get; private set; } = true;
    internal void Update(LocalizedText label, int order, bool isActive, string? metadataJson) { Label = label; Order = order; IsActive = isActive; MetadataJson = metadataJson; }
}

public enum SequenceReset { Never = 0, Yearly = 1, Monthly = 2 }

/// <summary>Document number generator: pattern tokens {PREFIX}, {YYYY}, {YY}, {MM}, {SEQ:n}, {LE}.</summary>
public sealed class NumberSequence : TenantEntity, IAggregateRoot
{
    private NumberSequence() { }
    public string Code { get; private set; } = default!;
    public string Prefix { get; private set; } = string.Empty;
    public string Pattern { get; private set; } = "{PREFIX}{SEQ:5}";
    public long NextValue { get; private set; } = 1;
    public SequenceReset Reset { get; private set; }
    public int? LastResetYear { get; private set; }
    public int? LastResetMonth { get; private set; }

    public static NumberSequence Create(Guid tenantId, string code, string prefix, string pattern, SequenceReset reset, long start = 1)
    {
        Rule.Ensure(pattern.Contains("{SEQ", StringComparison.Ordinal), "pattern_seq", "Pattern must contain a {SEQ:n} token.");
        return new NumberSequence { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 50).ToUpperInvariant(), Prefix = prefix, Pattern = pattern, Reset = reset, NextValue = start };
    }

    public void Update(string prefix, string pattern, SequenceReset reset)
    {
        Rule.Ensure(pattern.Contains("{SEQ", StringComparison.Ordinal), "pattern_seq", "Pattern must contain a {SEQ:n} token.");
        Prefix = prefix; Pattern = pattern; Reset = reset;
    }

    public string Next(DateTime now, string? legalEntityCode = null)
    {
        if (Reset == SequenceReset.Yearly && LastResetYear != now.Year) { NextValue = 1; LastResetYear = now.Year; }
        if (Reset == SequenceReset.Monthly && (LastResetYear != now.Year || LastResetMonth != now.Month)) { NextValue = 1; LastResetYear = now.Year; LastResetMonth = now.Month; }
        var value = NextValue++;
        var result = Pattern.Replace("{PREFIX}", Prefix).Replace("{YYYY}", now.Year.ToString("0000")).Replace("{YY}", (now.Year % 100).ToString("00"))
            .Replace("{MM}", now.Month.ToString("00")).Replace("{LE}", legalEntityCode ?? string.Empty);
        var start = result.IndexOf("{SEQ", StringComparison.Ordinal);
        var end = result.IndexOf('}', start);
        var token = result[start..(end + 1)];
        var width = token.Contains(':') && int.TryParse(token[5..^1], out var w) ? w : 1;
        return result.Replace(token, value.ToString().PadLeft(width, '0'));
    }
}

public enum RuleCategory { Eligibility = 0, Penalty = 1, Overtime = 2, Payroll = 3, Alert = 4, Validation = 5, Workflow = 6 }

/// <summary>Named expression in the rule engine (NCalc syntax), reusable by modules.</summary>
public sealed class BusinessRuleDefinition : TenantEntity, IAggregateRoot
{
    private BusinessRuleDefinition() { }
    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public RuleCategory Category { get; private set; }
    public string Expression { get; private set; } = default!;
    public string? ResultExpression { get; private set; }
    public string? Description { get; private set; }
    public int Priority { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static BusinessRuleDefinition Create(Guid tenantId, string code, string name, RuleCategory category, string expression, string? result = null, string? description = null, int priority = 0) =>
        new() { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 50).ToUpperInvariant(), Name = Guard.NotEmpty(name, nameof(name)), Category = category, Expression = Guard.NotEmpty(expression, nameof(expression), 4000), ResultExpression = result, Description = description, Priority = priority };

    public void Update(string name, string expression, string? result, string? description, int priority, bool isActive)
    {
        Name = Guard.NotEmpty(name, nameof(name)); Expression = Guard.NotEmpty(expression, nameof(expression), 4000); ResultExpression = result; Description = description; Priority = priority; IsActive = isActive;
    }
}

public enum NotificationChannel { InApp = 0, Email = 1, Sms = 2, Push = 3, WhatsApp = 4 }

/// <summary>Template per event/channel/language. Body uses {{mergeField}} placeholders.</summary>
public sealed class NotificationTemplate : TenantOptionalEntity, IAggregateRoot
{
    private NotificationTemplate() { }
    public string EventCode { get; private set; } = default!;
    public NotificationChannel Channel { get; private set; }
    public string Language { get; private set; } = "en";
    public string? Subject { get; private set; }
    public string Body { get; private set; } = default!;
    public bool IsActive { get; private set; } = true;

    public static NotificationTemplate Create(Guid? tenantId, string eventCode, NotificationChannel channel, string language, string? subject, string body) =>
        new() { TenantId = tenantId, EventCode = Guard.NotEmpty(eventCode, nameof(eventCode), 100), Channel = channel, Language = language, Subject = subject, Body = Guard.NotEmpty(body, nameof(body), 20000) };

    public void Update(string? subject, string body, bool isActive) { Subject = subject; Body = Guard.NotEmpty(body, nameof(body), 20000); IsActive = isActive; }
}

/// <summary>Letter/document template (HTML with merge fields) rendered to PDF.</summary>
public sealed class DocumentTemplate : TenantEntity, IAggregateRoot
{
    private DocumentTemplate() { }
    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public string Category { get; private set; } = "letter";
    public string Language { get; private set; } = "en";
    public string BodyHtml { get; private set; } = default!;
    public List<string> MergeFields { get; private set; } = [];
    public bool RequiresApproval { get; private set; } = true;
    public bool RequiresSignature { get; private set; }
    public bool AvailableInEss { get; private set; } = true;
    public bool IsActive { get; private set; } = true;

    public static DocumentTemplate Create(Guid tenantId, string code, LocalizedText name, string category, string language, string bodyHtml, IEnumerable<string> mergeFields) =>
        new() { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 50).ToUpperInvariant(), Name = name, Category = category, Language = language, BodyHtml = Guard.NotEmpty(bodyHtml, nameof(bodyHtml), 200000), MergeFields = mergeFields.ToList() };

    public void Update(LocalizedText name, string bodyHtml, IEnumerable<string> mergeFields, bool requiresApproval, bool requiresSignature, bool ess, bool isActive)
    {
        Name = name; BodyHtml = Guard.NotEmpty(bodyHtml, nameof(bodyHtml), 200000); MergeFields = mergeFields.ToList(); RequiresApproval = requiresApproval;
        RequiresSignature = requiresSignature; AvailableInEss = ess; IsActive = isActive;
    }
}

/// <summary>Per-tenant translation override for a UI/message key.</summary>
public sealed class TranslationOverride : TenantEntity, IAggregateRoot
{
    private TranslationOverride() { }
    public string Language { get; private set; } = default!;
    public string Key { get; private set; } = default!;
    public string Value { get; private set; } = default!;

    public static TranslationOverride Create(Guid tenantId, string language, string key, string value) =>
        new() { TenantId = tenantId, Language = language, Key = Guard.NotEmpty(key, nameof(key), 300), Value = value };
    public void Update(string value) => Value = value;
}
