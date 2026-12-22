using System.Text.Json;
using System.Text.Json.Nodes;
using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Domain.Common;
using HCM.Domain.Configuration;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Configuration;

public sealed record SettingDefinitionDto(string Key, string Category, LocalizedText Label, LocalizedText? Description, string JsonSchema, string DefaultValueJson,
    SettingScope LowestScope, SettingScope HighestScope, bool IsSensitive, string? RequiredModule);

public sealed record SettingValueDto(Guid Id, string Key, SettingScope Scope, string ScopeValue, string ValueJson, int Version, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
    string? ChangeNote, bool IsSystem, DateTime CreatedAt, string? CreatedBy);

[RequirePermission(Permissions.Settings.View)]
public sealed record ListSettingDefinitionsQuery(string? Category) : IQuery<IReadOnlyList<SettingDefinitionDto>>;

internal sealed class ListSettingDefinitionsHandler(IReadStore db, IFeatureGate features) : IRequestHandler<ListSettingDefinitionsQuery, IReadOnlyList<SettingDefinitionDto>>
{
    public async Task<IReadOnlyList<SettingDefinitionDto>> Handle(ListSettingDefinitionsQuery q, CancellationToken ct)
    {
        var defs = db.Query<SettingDefinition>();
        if (!string.IsNullOrWhiteSpace(q.Category)) defs = defs.Where(d => d.Category == q.Category);
        var modules = (await features.GetEntitlementsAsync(ct))?.Modules ?? [];
        return (await defs.OrderBy(d => d.Category).ThenBy(d => d.Key).ToListAsync(ct))
            .Where(d => d.RequiredModule is null || modules.Contains(d.RequiredModule))
            .Select(d => new SettingDefinitionDto(d.Key, d.Category, d.Label, d.Description, d.JsonSchema, d.DefaultValueJson, d.LowestScope, d.HighestScope, d.IsSensitive, d.RequiredModule))
            .ToList();
    }
}

/// <summary>All stored values (history included) for a setting key, system defaults first.</summary>
[RequirePermission(Permissions.Settings.View)]
public sealed record GetSettingValuesQuery(string Key, bool IncludeHistory = false) : IQuery<IReadOnlyList<SettingValueDto>>;

internal sealed class GetSettingValuesHandler(IReadStore db) : IRequestHandler<GetSettingValuesQuery, IReadOnlyList<SettingValueDto>>
{
    public async Task<IReadOnlyList<SettingValueDto>> Handle(GetSettingValuesQuery q, CancellationToken ct)
    {
        var values = db.Query<SettingValue>().Where(v => v.Key == q.Key);
        if (!q.IncludeHistory) values = values.Where(v => v.EffectiveTo == null);
        return (await values.OrderBy(v => v.Scope).ThenBy(v => v.ScopeValue).ThenByDescending(v => v.EffectiveFrom).ToListAsync(ct))
            .Select(v => new SettingValueDto(v.Id, v.Key, v.Scope, v.ScopeValue, v.ValueJson, v.Version, v.EffectiveFrom, v.EffectiveTo, v.ChangeNote, v.TenantId is null, v.CreatedAt, v.CreatedBy))
            .ToList();
    }
}

/// <summary>Effective (merged) value for a context — powers the "where does this value come from" explorer.</summary>
[RequirePermission(Permissions.Settings.View)]
public sealed record GetEffectiveSettingQuery(string Key, string? CountryCode, Guid? LegalEntityId, Guid? BranchId, Guid? DepartmentId, Guid? EmployeeId, DateOnly? AsOf)
    : IQuery<JsonNode?>;

internal sealed class GetEffectiveSettingHandler(ISettingsResolver resolver) : IRequestHandler<GetEffectiveSettingQuery, JsonNode?>
{
    public async Task<JsonNode?> Handle(GetEffectiveSettingQuery q, CancellationToken ct)
    {
        var json = await resolver.ResolveJsonAsync(q.Key, new SettingContext(q.CountryCode, q.LegalEntityId, q.BranchId, q.DepartmentId, q.EmployeeId, q.AsOf), ct);
        return json is null ? null : JsonNode.Parse(json);
    }
}

/// <summary>Saves a new effective-dated version of a setting at a scope; the previous open version is closed the day before.</summary>
[RequirePermission(Permissions.Settings.Manage)]
public sealed record SaveSettingValueCommand(string Key, SettingScope Scope, string? ScopeValue, string ValueJson, DateOnly EffectiveFrom, string? Note) : ICommand<Guid>;

public sealed class SaveSettingValueValidator : AbstractValidator<SaveSettingValueCommand>
{
    public SaveSettingValueValidator()
    {
        RuleFor(x => x.Key).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Scope).Must(s => s is not (SettingScope.System or SettingScope.Plan)).WithMessage("System and plan settings are managed by the platform.");
        RuleFor(x => x.ScopeValue).NotEmpty().When(x => x.Scope is not SettingScope.Tenant).WithMessage("Scope value is required for this scope.");
        RuleFor(x => x.ValueJson).Must(BeJson).WithMessage("Value must be valid JSON.");
    }

    private static bool BeJson(string json)
    {
        try { JsonNode.Parse(json); return true; }
        catch (JsonException) { return false; }
    }
}

/// <summary>A setting value for a legal entity, branch, department, country or employee may only be changed by users whose access reaches it.</summary>
internal static class SettingScopeAccess
{
    public static async Task EnsureAsync(IAccessService access, IReadStore db, SettingScope scope, string? value, CancellationToken ct)
    {
        string[] permissions = [Permissions.Settings.Manage];
        Guid? id = Guid.TryParse(value, out var g) ? g : null;
        switch (scope)
        {
            case SettingScope.LegalEntity:
                await access.EnsureLegalEntityAsync(id ?? throw new DomainException("A legal entity id is required.", "scope_value"), permissions, ct);
                break;
            case SettingScope.Branch:
                await access.EnsureLegalEntityAsync(await db.Query<Domain.Organization.Branch>().Where(b => b.Id == id).Select(b => (Guid?)b.LegalEntityId).FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException("Branch", value ?? ""), permissions, ct);
                break;
            case SettingScope.Department:
                await access.EnsureLegalEntityAsync(await db.Query<Domain.Organization.Department>().Where(d => d.Id == id).Select(d => (Guid?)d.LegalEntityId).FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException("Department", value ?? ""), permissions, ct);
                break;
            case SettingScope.Country:
            {
                var code = value?.Trim().ToUpperInvariant();
                var entities = await db.Query<Domain.Organization.LegalEntity>().Where(l => l.CountryCode == code).Select(l => l.Id).ToListAsync(ct);
                try
                {
                    foreach (var entity in entities) await access.EnsureLegalEntityAsync(entity, permissions, ct);
                    if (entities.Count == 0) await access.EnsureLegalEntityAsync(null, permissions, ct);
                }
                catch (ForbiddenException) { throw new ForbiddenException("A country-level setting needs access to every legal entity in that country."); }
                break;
            }
            case SettingScope.Employee:
                await access.EnsureCanAccessEmployeeAsync(id ?? throw new DomainException("An employee id is required.", "scope_value"), Permissions.Settings.Manage, ct);
                break;
            default:
                await access.EnsureLegalEntityAsync(null, permissions, ct);
                break;
        }
    }
}

internal sealed class SaveSettingValueHandler(IRepository<SettingValue> repo, IReadStore db, ITenantContext tenant, ISettingsResolver resolver, IAccessService access)
    : IRequestHandler<SaveSettingValueCommand, Guid>
{
    public async Task<Guid> Handle(SaveSettingValueCommand c, CancellationToken ct)
    {
        await SettingScopeAccess.EnsureAsync(access, db, c.Scope, c.ScopeValue, ct);
        var def = await db.Query<SettingDefinition>().FirstOrDefaultAsync(d => d.Key == c.Key, ct) ?? throw new NotFoundException("SettingDefinition", c.Key);
        if (!def.AllowsScope(c.Scope)) throw new DomainException($"Setting {c.Key} cannot be set at {c.Scope} level (allowed {def.LowestScope}–{def.HighestScope}).", "scope_not_allowed");
        var tenantId = tenant.RequireTenantId();
        var scopeValue = c.Scope == SettingScope.Tenant ? "" : c.ScopeValue!.Trim();
        var open = await repo.ListAsync(new AdHocSpecification<SettingValue>(v => v.TenantId == tenantId && v.Key == c.Key && v.Scope == c.Scope && v.ScopeValue == scopeValue
            && (v.EffectiveTo == null || v.EffectiveTo >= c.EffectiveFrom)), ct);
        if (open.Any(v => v.EffectiveFrom >= c.EffectiveFrom && v.EffectiveFrom != c.EffectiveFrom))
            throw new DomainException("A later version already exists; choose an effective date after it.", "future_version_exists");
        var version = 1 + await db.Query<SettingValue>().Where(v => v.TenantId == tenantId && v.Key == c.Key && v.Scope == c.Scope && v.ScopeValue == scopeValue).CountAsync(ct);
        foreach (var v in open)
        {
            if (v.EffectiveFrom == c.EffectiveFrom) repo.Remove(v); // same-day edit replaces the version
            else v.Close(c.EffectiveFrom.AddDays(-1));
        }
        // Normalise JSON formatting.
        var normalized = JsonNode.Parse(c.ValueJson)?.ToJsonString() ?? "null";
        var value = SettingValue.Create(tenantId, c.Key, c.Scope, scopeValue, normalized, c.EffectiveFrom, version, c.Note);
        await repo.AddAsync(value, ct);
        await resolver.InvalidateAsync(c.Key, ct);
        return value.Id;
    }
}

[RequirePermission(Permissions.Settings.Manage)]
public sealed record DeleteSettingValueCommand(Guid Id) : ICommand;

internal sealed class DeleteSettingValueHandler(IRepository<SettingValue> repo, ISettingsResolver resolver, IAccessService access, IReadStore db) : IRequestHandler<DeleteSettingValueCommand>
{
    public async Task Handle(DeleteSettingValueCommand c, CancellationToken ct)
    {
        var v = await repo.GetRequiredAsync(c.Id, ct);
        if (v.TenantId is null) throw new ForbiddenException("System values cannot be deleted.");
        await SettingScopeAccess.EnsureAsync(access, db, v.Scope, v.ScopeValue, ct);
        repo.Remove(v);
        await resolver.InvalidateAsync(v.Key, ct);
    }
}

/// <summary>Configuration package (settings, menus, lookups, sequences, rules, templates, translations) for tenant-to-tenant or sandbox-to-prod transfer.</summary>
public sealed record ConfigurationPackage(int FormatVersion, DateTime ExportedAt, IReadOnlyList<PackageSetting> Settings, IReadOnlyList<PackageMenu> Menus,
    IReadOnlyList<PackageLookup> Lookups, IReadOnlyList<PackageSequence> Sequences, IReadOnlyList<PackageRule> Rules, IReadOnlyList<PackageNotificationTemplate> NotificationTemplates,
    IReadOnlyList<PackageTranslation> Translations, IReadOnlyList<PackageForm> Forms);
public sealed record PackageSetting(string Key, SettingScope Scope, string ScopeValue, string ValueJson, DateOnly EffectiveFrom);
public sealed record PackageMenu(string Key, string? ParentKey, LocalizedText Label, string Icon, string? AccentColor, string? Route, int Order, string? Permission, string? Module,
    List<string> Countries, bool Visible, bool MobileTab, bool IsGroup);
public sealed record PackageLookup(string Code, LocalizedText Name, IReadOnlyList<PackageLookupValue> Values);
public sealed record PackageLookupValue(string Code, LocalizedText Label, int Order, string? ParentCode, string? MetadataJson, bool IsActive);
public sealed record PackageSequence(string Code, string Prefix, string Pattern, SequenceReset Reset);
public sealed record PackageRule(string Code, string Name, RuleCategory Category, string Expression, string? ResultExpression, string? Description, int Priority, bool IsActive);
public sealed record PackageNotificationTemplate(string EventCode, NotificationChannel Channel, string Language, string? Subject, string Body, bool IsActive);
public sealed record PackageTranslation(string Language, string Key, string Value);
public sealed record PackageForm(string EntityType, string? CountryCode, string? Role, string SchemaJson);

[RequirePermission(Permissions.Settings.Import)]
public sealed record ExportConfigurationQuery : IQuery<ConfigurationPackage>;

internal sealed class ExportConfigurationHandler(IReadStore db, ITenantContext tenant, IClock clock) : IRequestHandler<ExportConfigurationQuery, ConfigurationPackage>
{
    public async Task<ConfigurationPackage> Handle(ExportConfigurationQuery q, CancellationToken ct)
    {
        var t = tenant.RequireTenantId();
        // Entity-id scoped settings (legal entity/branch/department/employee) do not transfer between tenants.
        var settings = await db.Query<SettingValue>().Where(v => v.TenantId == t && v.EffectiveTo == null && (v.Scope == SettingScope.Tenant || v.Scope == SettingScope.Country))
            .Select(v => new PackageSetting(v.Key, v.Scope, v.ScopeValue, v.ValueJson, v.EffectiveFrom)).ToListAsync(ct);
        var menus = (await db.Query<MenuItem>().Where(m => m.TenantId == t).ToListAsync(ct))
            .Select(m => new PackageMenu(m.Key, m.ParentKey, m.Label, m.Icon, m.AccentColor, m.Route, m.Order, m.RequiredPermission, m.RequiredModule, m.CountryCodes, m.IsVisible, m.ShowInMobileTabBar, m.IsGroup)).ToList();
        var lookups = (await db.Query<LookupType>().Include(l => l.Values).Where(l => l.TenantId == t).ToListAsync(ct))
            .Select(l => new PackageLookup(l.Code, l.Name, l.Values.Select(v => new PackageLookupValue(v.Code, v.Label, v.Order, v.ParentCode, v.MetadataJson, v.IsActive)).ToList())).ToList();
        var sequences = await db.Query<NumberSequence>().Select(s => new PackageSequence(s.Code, s.Prefix, s.Pattern, s.Reset)).ToListAsync(ct);
        var rules = await db.Query<BusinessRuleDefinition>().Select(r => new PackageRule(r.Code, r.Name, r.Category, r.Expression, r.ResultExpression, r.Description, r.Priority, r.IsActive)).ToListAsync(ct);
        var templates = await db.Query<NotificationTemplate>().Where(n => n.TenantId == t)
            .Select(n => new PackageNotificationTemplate(n.EventCode, n.Channel, n.Language, n.Subject, n.Body, n.IsActive)).ToListAsync(ct);
        var translations = await db.Query<TranslationOverride>().Select(x => new PackageTranslation(x.Language, x.Key, x.Value)).ToListAsync(ct);
        var forms = await db.Query<FormLayout>().Where(f => f.TenantId == t && f.IsActive).Select(f => new PackageForm(f.EntityType, f.CountryCode, f.Role, f.SchemaJson)).ToListAsync(ct);
        return new ConfigurationPackage(1, clock.UtcNow, settings, menus, lookups, sequences, rules, templates, translations, forms);
    }
}

public sealed record ImportConfigurationResult(int Settings, int Menus, int Lookups, int Sequences, int Rules, int Templates, int Translations, int Forms);

[RequirePermission(Permissions.Settings.Import), TenantWide]
public sealed record ImportConfigurationCommand(ConfigurationPackage Package, bool Overwrite) : ICommand<ImportConfigurationResult>;

internal sealed class ImportConfigurationHandler(
    IRepository<SettingValue> settings, IRepository<MenuItem> menus, IRepository<LookupType> lookups, IRepository<NumberSequence> sequences, IRepository<BusinessRuleDefinition> rules,
    IRepository<NotificationTemplate> templates, IRepository<TranslationOverride> translations, IRepository<FormLayout> forms, IReadStore db, ITenantContext tenant, IClock clock,
    ISettingsResolver resolver, ICacheService cache) : IRequestHandler<ImportConfigurationCommand, ImportConfigurationResult>
{
    public async Task<ImportConfigurationResult> Handle(ImportConfigurationCommand c, CancellationToken ct)
    {
        var t = tenant.RequireTenantId();
        var p = c.Package;
        if (p.FormatVersion != 1) throw new DomainException($"Unsupported package version {p.FormatVersion}.", "package_version");
        var today = clock.TodayIn("UTC");
        int nSettings = 0, nMenus = 0, nLookups = 0, nSeq = 0, nRules = 0, nTemplates = 0, nTrans = 0, nForms = 0;

        var knownKeys = (await db.Query<SettingDefinition>().Select(d => d.Key).ToListAsync(ct)).ToHashSet();
        foreach (var s in p.Settings.Where(s => knownKeys.Contains(s.Key) && s.Scope is SettingScope.Tenant or SettingScope.Country))
        {
            var current = await settings.ListAsync(new AdHocSpecification<SettingValue>(v => v.TenantId == t && v.Key == s.Key && v.Scope == s.Scope && v.ScopeValue == s.ScopeValue && v.EffectiveTo == null), ct);
            if (current.Count > 0 && !c.Overwrite) continue;
            foreach (var v in current) v.Close(today.AddDays(-1) < v.EffectiveFrom ? v.EffectiveFrom : today.AddDays(-1));
            await settings.AddAsync(SettingValue.Create(t, s.Key, s.Scope, s.ScopeValue, s.ValueJson, today, current.Count + 1, "Imported"), ct);
            nSettings++;
        }

        var existingMenus = (await menus.ListAsync(new AdHocSpecification<MenuItem>(m => m.TenantId == t), ct)).ToDictionary(m => m.Key);
        foreach (var m in p.Menus)
        {
            if (existingMenus.TryGetValue(m.Key, out var e))
            {
                if (!c.Overwrite) continue;
                e.Update(m.ParentKey, m.Label, m.Icon, m.AccentColor, m.Route, m.Order, m.Permission, m.Module, m.Countries, m.Visible, m.MobileTab);
            }
            else
            {
                var item = MenuItem.Create(t, m.Key, m.ParentKey, m.Label, m.Icon, m.Route, m.Order, m.Permission, m.Module, m.AccentColor, m.IsGroup, m.MobileTab);
                item.Update(m.ParentKey, m.Label, m.Icon, m.AccentColor, m.Route, m.Order, m.Permission, m.Module, m.Countries, m.Visible, m.MobileTab);
                await menus.AddAsync(item, ct);
            }
            nMenus++;
        }

        foreach (var l in p.Lookups)
        {
            var type = await lookups.FirstOrDefaultAsync(new AdHocSpecification<LookupType>(x => x.TenantId == t && x.Code == l.Code, false, nameof(LookupType.Values)), ct);
            if (type is null) { type = LookupType.Create(t, l.Code, l.Name); await lookups.AddAsync(type, ct); }
            else if (!c.Overwrite) continue;
            type.Rename(l.Name);
            foreach (var v in l.Values)
            {
                var existing = type.Values.FirstOrDefault(x => x.Code == v.Code.ToUpperInvariant());
                if (existing is null) { var added = type.AddValue(v.Code, v.Label, v.Order, v.ParentCode, v.MetadataJson); if (!v.IsActive) type.UpdateValue(added.Id, v.Label, v.Order, false, v.MetadataJson); }
                else type.UpdateValue(existing.Id, v.Label, v.Order, v.IsActive, v.MetadataJson);
            }
            nLookups++;
        }

        foreach (var s in p.Sequences)
        {
            var seq = await sequences.FirstOrDefaultAsync(new AdHocSpecification<NumberSequence>(x => x.Code == s.Code), ct);
            if (seq is null) await sequences.AddAsync(NumberSequence.Create(t, s.Code, s.Prefix, s.Pattern, s.Reset), ct);
            else if (c.Overwrite) seq.Update(s.Prefix, s.Pattern, s.Reset);
            else continue;
            nSeq++;
        }

        foreach (var r in p.Rules)
        {
            var rule = await rules.FirstOrDefaultAsync(new AdHocSpecification<BusinessRuleDefinition>(x => x.Code == r.Code), ct);
            if (rule is null) { rule = BusinessRuleDefinition.Create(t, r.Code, r.Name, r.Category, r.Expression, r.ResultExpression, r.Description, r.Priority); await rules.AddAsync(rule, ct); }
            else if (!c.Overwrite) continue;
            rule.Update(r.Name, r.Expression, r.ResultExpression, r.Description, r.Priority, r.IsActive);
            nRules++;
        }

        foreach (var n in p.NotificationTemplates)
        {
            var tpl = await templates.FirstOrDefaultAsync(new AdHocSpecification<NotificationTemplate>(x => x.TenantId == t && x.EventCode == n.EventCode && x.Channel == n.Channel && x.Language == n.Language), ct);
            if (tpl is null) { tpl = NotificationTemplate.Create(t, n.EventCode, n.Channel, n.Language, n.Subject, n.Body); await templates.AddAsync(tpl, ct); }
            else if (!c.Overwrite) continue;
            tpl.Update(n.Subject, n.Body, n.IsActive);
            nTemplates++;
        }

        foreach (var tr in p.Translations)
        {
            var existing = await translations.FirstOrDefaultAsync(new AdHocSpecification<TranslationOverride>(x => x.Language == tr.Language && x.Key == tr.Key), ct);
            if (existing is null) await translations.AddAsync(TranslationOverride.Create(t, tr.Language, tr.Key, tr.Value), ct);
            else if (c.Overwrite) existing.Update(tr.Value);
            else continue;
            nTrans++;
        }

        foreach (var f in p.Forms)
        {
            var form = await forms.FirstOrDefaultAsync(new AdHocSpecification<FormLayout>(x => x.TenantId == t && x.EntityType == f.EntityType && x.CountryCode == f.CountryCode && x.Role == f.Role), ct);
            if (form is null) await forms.AddAsync(FormLayout.Create(t, f.EntityType, f.SchemaJson, f.CountryCode, f.Role), ct);
            else if (c.Overwrite) form.UpdateSchema(f.SchemaJson);
            else continue;
            nForms++;
        }

        await resolver.InvalidateAsync(null, ct);
        await cache.RemoveByPrefixAsync($"t:{t}:", ct);
        return new ImportConfigurationResult(nSettings, nMenus, nLookups, nSeq, nRules, nTemplates, nTrans, nForms);
    }
}
