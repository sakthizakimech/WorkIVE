using System.Text.Json;
using System.Text.Json.Nodes;
using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Rules;
using HCM.Domain.Common;
using HCM.Domain.Configuration;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Configuration;

// ======================= Menus =======================

public sealed record MenuItemDto(Guid Id, string Key, string? ParentKey, LocalizedText Label, string Icon, string? AccentColor, string? Route, int Order, string? RequiredPermission,
    string? RequiredModule, IReadOnlyList<string> CountryCodes, bool IsVisible, bool ShowInMobileTabBar, bool IsGroup, bool IsOverridden, bool IsCustom);

[RequirePermission(Permissions.Settings.MenuManage)]
public sealed record ListMenuItemsQuery : IQuery<IReadOnlyList<MenuItemDto>>;

internal sealed class ListMenuItemsHandler(IReadStore db) : IRequestHandler<ListMenuItemsQuery, IReadOnlyList<MenuItemDto>>
{
    public async Task<IReadOnlyList<MenuItemDto>> Handle(ListMenuItemsQuery q, CancellationToken ct)
    {
        var all = await db.Query<MenuItem>().ToListAsync(ct);
        var systemKeys = all.Where(m => m.TenantId is null).Select(m => m.Key).ToHashSet();
        return all.GroupBy(m => m.Key).Select(g => g.OrderByDescending(m => m.TenantId.HasValue).First())
            .OrderBy(m => m.ParentKey).ThenBy(m => m.Order)
            .Select(m => new MenuItemDto(m.Id, m.Key, m.ParentKey, m.Label, m.Icon, m.AccentColor, m.Route, m.Order, m.RequiredPermission, m.RequiredModule, m.CountryCodes, m.IsVisible,
                m.ShowInMobileTabBar, m.IsGroup, m.TenantId is not null && systemKeys.Contains(m.Key), m.TenantId is not null && !systemKeys.Contains(m.Key))).ToList();
    }
}

/// <summary>Saves a menu item. Editing a system item creates a tenant override with the same key.</summary>
[RequirePermission(Permissions.Settings.MenuManage), TenantWide]
public sealed record SaveMenuItemCommand(string Key, string? ParentKey, LocalizedText Label, string Icon, string? AccentColor, string? Route, int Order, string? RequiredPermission,
    string? RequiredModule, IReadOnlyList<string> CountryCodes, bool IsVisible, bool ShowInMobileTabBar, bool IsGroup) : ICommand<Guid>;

public sealed class SaveMenuItemValidator : AbstractValidator<SaveMenuItemCommand>
{
    public SaveMenuItemValidator()
    {
        RuleFor(x => x.Key).NotEmpty().MaximumLength(100).Matches("^[a-z0-9_.\\-]+$").WithMessage("Key may contain lowercase letters, digits, '.', '_' and '-'.");
        RuleFor(x => x.Route).Must(r => r is null || r.StartsWith('/') || r.StartsWith("https://", StringComparison.Ordinal)).WithMessage("Route must be an app path or https URL.");
        RuleFor(x => x.RequiredPermission).Must(p => p is null || Permissions.Exists(p)).WithMessage("Unknown permission.");
    }
}

internal sealed class SaveMenuItemHandler(IRepository<MenuItem> repo, ITenantContext tenant, ICacheService cache) : IRequestHandler<SaveMenuItemCommand, Guid>
{
    public async Task<Guid> Handle(SaveMenuItemCommand c, CancellationToken ct)
    {
        var t = tenant.RequireTenantId();
        var items = await repo.ListAsync(new AdHocSpecification<MenuItem>(m => m.Key == c.Key), ct);
        var item = items.FirstOrDefault(m => m.TenantId == t);
        if (item is null)
        {
            var system = items.FirstOrDefault(m => m.TenantId is null);
            item = system?.CloneForTenant(t) ?? MenuItem.Create(t, c.Key, c.ParentKey, c.Label, c.Icon, c.Route, c.Order, c.RequiredPermission, c.RequiredModule, c.AccentColor, c.IsGroup, c.ShowInMobileTabBar);
            await repo.AddAsync(item, ct);
        }
        item.Update(c.ParentKey, c.Label, c.Icon, c.AccentColor, c.Route, c.Order, c.RequiredPermission, c.RequiredModule, c.CountryCodes, c.IsVisible, c.ShowInMobileTabBar);
        await cache.RemoveByPrefixAsync($"t:{t}:menu", ct);
        return item.Id;
    }
}

/// <summary>Removes a tenant override (reverting to the system item) or deletes a custom item.</summary>
[RequirePermission(Permissions.Settings.MenuManage), TenantWide]
public sealed record ResetMenuItemCommand(string Key) : ICommand;

internal sealed class ResetMenuItemHandler(IRepository<MenuItem> repo, ITenantContext tenant) : IRequestHandler<ResetMenuItemCommand>
{
    public async Task Handle(ResetMenuItemCommand c, CancellationToken ct)
    {
        var t = tenant.RequireTenantId();
        var item = await repo.FirstOrDefaultAsync(new AdHocSpecification<MenuItem>(m => m.Key == c.Key && m.TenantId == t), ct) ?? throw new NotFoundException("MenuItem", c.Key);
        repo.Remove(item);
    }
}

public sealed record MenuOrderInput(string Key, string? ParentKey, int Order);

[RequirePermission(Permissions.Settings.MenuManage), TenantWide]
public sealed record ReorderMenuCommand(IReadOnlyList<MenuOrderInput> Items) : ICommand;

internal sealed class ReorderMenuHandler(IRepository<MenuItem> repo, ITenantContext tenant) : IRequestHandler<ReorderMenuCommand>
{
    public async Task Handle(ReorderMenuCommand c, CancellationToken ct)
    {
        var t = tenant.RequireTenantId();
        var keys = c.Items.Select(i => i.Key).ToList();
        var all = await repo.ListAsync(new AdHocSpecification<MenuItem>(m => keys.Contains(m.Key)), ct);
        foreach (var input in c.Items)
        {
            var item = all.FirstOrDefault(m => m.Key == input.Key && m.TenantId == t);
            if (item is null)
            {
                var system = all.FirstOrDefault(m => m.Key == input.Key && m.TenantId is null);
                if (system is null) continue;
                item = system.CloneForTenant(t);
                await repo.AddAsync(item, ct);
            }
            item.Update(input.ParentKey, item.Label, item.Icon, item.AccentColor, item.Route, input.Order, item.RequiredPermission, item.RequiredModule, item.CountryCodes, item.IsVisible, item.ShowInMobileTabBar);
        }
    }
}

// ======================= Forms =======================

public sealed record FormLayoutDto(Guid Id, string EntityType, string? CountryCode, string? Role, string SchemaJson, int Version, bool IsSystem);

/// <summary>Resolves the form for an entity: tenant+country+role → tenant+country → tenant+role → tenant → system.</summary>
[Authenticated]
public sealed record GetFormLayoutQuery(string EntityType, string? CountryCode, string? Role) : IQuery<FormLayoutDto?>;

internal sealed class GetFormLayoutHandler(IReadStore db) : IRequestHandler<GetFormLayoutQuery, FormLayoutDto?>
{
    public async Task<FormLayoutDto?> Handle(GetFormLayoutQuery q, CancellationToken ct)
    {
        var forms = await db.Query<FormLayout>().Where(f => f.EntityType == q.EntityType && f.IsActive).ToListAsync(ct);
        var best = forms
            .Where(f => (f.CountryCode == null || f.CountryCode == q.CountryCode) && (f.Role == null || f.Role == q.Role))
            .OrderByDescending(f => f.TenantId.HasValue).ThenByDescending(f => f.CountryCode != null).ThenByDescending(f => f.Role != null)
            .FirstOrDefault();
        return best is null ? null : new FormLayoutDto(best.Id, best.EntityType, best.CountryCode, best.Role, best.SchemaJson, best.Version, best.TenantId is null);
    }
}

[RequirePermission(Permissions.Settings.FormManage)]
public sealed record ListFormLayoutsQuery(string? EntityType) : IQuery<IReadOnlyList<FormLayoutDto>>;

internal sealed class ListFormLayoutsHandler(IReadStore db) : IRequestHandler<ListFormLayoutsQuery, IReadOnlyList<FormLayoutDto>>
{
    public async Task<IReadOnlyList<FormLayoutDto>> Handle(ListFormLayoutsQuery q, CancellationToken ct)
    {
        var forms = db.Query<FormLayout>().Where(f => f.IsActive);
        if (q.EntityType is not null) forms = forms.Where(f => f.EntityType == q.EntityType);
        return (await forms.OrderBy(f => f.EntityType).ToListAsync(ct))
            .Select(f => new FormLayoutDto(f.Id, f.EntityType, f.CountryCode, f.Role, f.SchemaJson, f.Version, f.TenantId is null)).ToList();
    }
}

[RequirePermission(Permissions.Settings.FormManage), TenantWide]
public sealed record SaveFormLayoutCommand(string EntityType, string? CountryCode, string? Role, string SchemaJson) : ICommand<Guid>;

public sealed class SaveFormLayoutValidator : AbstractValidator<SaveFormLayoutCommand>
{
    public SaveFormLayoutValidator()
    {
        RuleFor(x => x.EntityType).NotEmpty().MaximumLength(100);
        RuleFor(x => x.SchemaJson).Must(BeFormSchema).WithMessage("Schema must be a JSON object with a 'sections' array.");
    }

    private static bool BeFormSchema(string json)
    {
        try { return JsonNode.Parse(json) is JsonObject o && o["sections"] is JsonArray; }
        catch (JsonException) { return false; }
    }
}

internal sealed class SaveFormLayoutHandler(IRepository<FormLayout> repo, ITenantContext tenant) : IRequestHandler<SaveFormLayoutCommand, Guid>
{
    public async Task<Guid> Handle(SaveFormLayoutCommand c, CancellationToken ct)
    {
        var t = tenant.RequireTenantId();
        var form = await repo.FirstOrDefaultAsync(new AdHocSpecification<FormLayout>(f => f.TenantId == t && f.EntityType == c.EntityType && f.CountryCode == c.CountryCode && f.Role == c.Role), ct);
        if (form is null) { form = FormLayout.Create(t, c.EntityType, c.SchemaJson, c.CountryCode, c.Role); await repo.AddAsync(form, ct); }
        else { form.UpdateSchema(c.SchemaJson); form.SetActive(true); }
        return form.Id;
    }
}

[RequirePermission(Permissions.Settings.FormManage), TenantWide]
public sealed record ResetFormLayoutCommand(Guid Id) : ICommand;

internal sealed class ResetFormLayoutHandler(IRepository<FormLayout> repo) : IRequestHandler<ResetFormLayoutCommand>
{
    public async Task Handle(ResetFormLayoutCommand c, CancellationToken ct)
    {
        var f = await repo.GetRequiredAsync(c.Id, ct);
        if (f.TenantId is null) throw new ForbiddenException("System forms cannot be removed.");
        repo.Remove(f);
    }
}

// ======================= List views =======================

public sealed record ListViewDto(Guid Id, string EntityType, string Name, bool IsShared, bool IsMine, string ColumnsJson, string FiltersJson, string? SortJson, bool IsDefault);

[Authenticated]
public sealed record GetListViewsQuery(string EntityType) : IQuery<IReadOnlyList<ListViewDto>>;

internal sealed class GetListViewsHandler(IReadStore db, ICurrentUser user) : IRequestHandler<GetListViewsQuery, IReadOnlyList<ListViewDto>>
{
    public async Task<IReadOnlyList<ListViewDto>> Handle(GetListViewsQuery q, CancellationToken ct)
    {
        var me = user.RequireUserId();
        return await db.Query<ListView>().Where(v => v.EntityType == q.EntityType && (v.OwnerUserId == null || v.OwnerUserId == me))
            .OrderByDescending(v => v.IsDefault).ThenBy(v => v.Name)
            .Select(v => new ListViewDto(v.Id, v.EntityType, v.Name, v.OwnerUserId == null, v.OwnerUserId == me, v.ColumnsJson, v.FiltersJson, v.SortJson, v.IsDefault)).ToListAsync(ct);
    }
}

[Authenticated]
public sealed record SaveListViewCommand(Guid? Id, string EntityType, string Name, bool Shared, string ColumnsJson, string FiltersJson, string? SortJson, bool IsDefault) : ICommand<Guid>;

internal sealed class SaveListViewHandler(IRepository<ListView> repo, ICurrentUser user, ITenantContext tenant, Common.Security.IAccessService access) : IRequestHandler<SaveListViewCommand, Guid>
{
    public async Task<Guid> Handle(SaveListViewCommand c, CancellationToken ct)
    {
        var me = user.RequireUserId();
        if (c.Shared) await access.EnsurePermissionAsync(Permissions.Settings.Manage, ct);
        if (c.IsDefault)
        {
            var defaults = await repo.ListAsync(new AdHocSpecification<ListView>(v => v.EntityType == c.EntityType && v.IsDefault && (c.Shared ? v.OwnerUserId == null : v.OwnerUserId == me)), ct);
            foreach (var d in defaults.Where(d => d.Id != c.Id)) d.Update(d.Name, d.ColumnsJson, d.FiltersJson, d.SortJson, false);
        }
        if (c.Id is null)
        {
            var view = ListView.Create(tenant.RequireTenantId(), c.EntityType, c.Name, c.Shared ? null : me, c.ColumnsJson, c.FiltersJson, c.SortJson, c.IsDefault);
            await repo.AddAsync(view, ct);
            return view.Id;
        }
        var existing = await repo.GetRequiredAsync(c.Id.Value, ct);
        if (existing.OwnerUserId != me && !(existing.IsShared && await access.HasPermissionAsync(Permissions.Settings.Manage, ct))) throw new ForbiddenException();
        existing.Update(c.Name, c.ColumnsJson, c.FiltersJson, c.SortJson, c.IsDefault);
        return existing.Id;
    }
}

[Authenticated]
public sealed record DeleteListViewCommand(Guid Id) : ICommand;

internal sealed class DeleteListViewHandler(IRepository<ListView> repo, ICurrentUser user, Common.Security.IAccessService access) : IRequestHandler<DeleteListViewCommand>
{
    public async Task Handle(DeleteListViewCommand c, CancellationToken ct)
    {
        var v = await repo.GetRequiredAsync(c.Id, ct);
        if (v.OwnerUserId != user.UserId && !(v.IsShared && await access.HasPermissionAsync(Permissions.Settings.Manage, ct))) throw new ForbiddenException();
        repo.Remove(v);
    }
}

// ======================= Lookups =======================

public sealed record LookupValueDto(Guid Id, string Code, LocalizedText Label, int Order, string? ParentCode, string? MetadataJson, bool IsActive);
public sealed record LookupTypeDto(Guid Id, string Code, LocalizedText Name, bool IsSystem, bool IsOverridden, IReadOnlyList<LookupValueDto> Values);
public sealed record LookupOption(string Code, string Label, string? ParentCode);

[RequirePermission(Permissions.Settings.LookupManage)]
public sealed record ListLookupTypesQuery : IQuery<IReadOnlyList<LookupTypeDto>>;

internal sealed class ListLookupTypesHandler(IReadStore db) : IRequestHandler<ListLookupTypesQuery, IReadOnlyList<LookupTypeDto>>
{
    public async Task<IReadOnlyList<LookupTypeDto>> Handle(ListLookupTypesQuery q, CancellationToken ct)
    {
        var all = await db.Query<LookupType>().Include(l => l.Values).ToListAsync(ct);
        var systemCodes = all.Where(l => l.TenantId is null).Select(l => l.Code).ToHashSet();
        return all.GroupBy(l => l.Code).Select(g => g.OrderByDescending(l => l.TenantId.HasValue).First()).OrderBy(l => l.Code)
            .Select(l => new LookupTypeDto(l.Id, l.Code, l.Name, l.IsSystem, l.TenantId is not null && systemCodes.Contains(l.Code),
                l.Values.Select(v => new LookupValueDto(v.Id, v.Code, v.Label, v.Order, v.ParentCode, v.MetadataJson, v.IsActive)).ToList())).ToList();
    }
}

/// <summary>Dropdown options for any lookup (tenant override wins over system list).</summary>
[Authenticated]
public sealed record GetLookupOptionsQuery(string Code, string? ParentCode = null) : IQuery<IReadOnlyList<LookupOption>>;

internal sealed class GetLookupOptionsHandler(IReadStore db, ICurrentUser user, ICacheService cache, ITenantContext tenant) : IRequestHandler<GetLookupOptionsQuery, IReadOnlyList<LookupOption>>
{
    public async Task<IReadOnlyList<LookupOption>> Handle(GetLookupOptionsQuery q, CancellationToken ct)
    {
        var code = q.Code.ToUpperInvariant();
        var values = await cache.GetOrCreateAsync($"t:{tenant.TenantId}:lookup:{code}", async c =>
        {
            var types = await db.Query<LookupType>().Include(l => l.Values).Where(l => l.Code == code).ToListAsync(c);
            var type = types.OrderByDescending(l => l.TenantId.HasValue).FirstOrDefault();
            return type?.Values.Where(v => v.IsActive).OrderBy(v => v.Order).Select(v => new LookupValueDto(v.Id, v.Code, v.Label, v.Order, v.ParentCode, v.MetadataJson, v.IsActive)).ToList() ?? [];
        }, TimeSpan.FromMinutes(30), ct);
        return values.Where(v => q.ParentCode is null || v.ParentCode == q.ParentCode).Select(v => new LookupOption(v.Code, v.Label.Resolve(user.Culture), v.ParentCode)).ToList();
    }
}

[RequirePermission(Permissions.Settings.LookupManage), TenantWide]
public sealed record SaveLookupTypeCommand(string Code, LocalizedText Name, IReadOnlyList<LookupValueDto> Values) : ICommand<Guid>;

internal sealed class SaveLookupTypeHandler(IRepository<LookupType> repo, ITenantContext tenant, ICacheService cache) : IRequestHandler<SaveLookupTypeCommand, Guid>
{
    public async Task<Guid> Handle(SaveLookupTypeCommand c, CancellationToken ct)
    {
        var t = tenant.RequireTenantId();
        var code = c.Code.ToUpperInvariant();
        var type = await repo.FirstOrDefaultAsync(new AdHocSpecification<LookupType>(l => l.Code == code && l.TenantId == t, false, nameof(LookupType.Values)), ct);
        if (type is null)
        {
            // Overriding a system lookup starts from a copy of its values.
            var system = await repo.FirstOrDefaultAsync(new AdHocSpecification<LookupType>(l => l.Code == code && l.TenantId == null, true, nameof(LookupType.Values)), ct);
            type = LookupType.Create(t, code, c.Name, system?.IsSystem ?? false);
            await repo.AddAsync(type, ct);
        }
        type.Rename(c.Name);
        var incoming = c.Values.Select(v => v.Code.ToUpperInvariant()).ToHashSet();
        foreach (var removed in type.Values.Where(v => !incoming.Contains(v.Code)).ToList()) type.RemoveValue(removed.Id);
        foreach (var v in c.Values)
        {
            var existing = type.Values.FirstOrDefault(x => x.Code == v.Code.ToUpperInvariant());
            if (existing is null) existing = type.AddValue(v.Code, v.Label, v.Order, v.ParentCode, v.MetadataJson);
            type.UpdateValue(existing.Id, v.Label, v.Order, v.IsActive, v.MetadataJson);
        }
        await cache.RemoveAsync($"t:{t}:lookup:{code}", ct);
        return type.Id;
    }
}

// ======================= Number sequences =======================

public sealed record NumberSequenceDto(Guid Id, string Code, string Prefix, string Pattern, SequenceReset Reset, long NextValue, string Preview);

[RequirePermission(Permissions.Settings.SequenceManage)]
public sealed record ListNumberSequencesQuery : IQuery<IReadOnlyList<NumberSequenceDto>>;

internal sealed class ListNumberSequencesHandler(IReadStore db, IClock clock) : IRequestHandler<ListNumberSequencesQuery, IReadOnlyList<NumberSequenceDto>>
{
    public async Task<IReadOnlyList<NumberSequenceDto>> Handle(ListNumberSequencesQuery q, CancellationToken ct) =>
        (await db.Query<NumberSequence>().OrderBy(s => s.Code).ToListAsync(ct))
        .Select(s => new NumberSequenceDto(s.Id, s.Code, s.Prefix, s.Pattern, s.Reset, s.NextValue, SequencePreview.Render(s.Prefix, s.Pattern, s.NextValue, clock.UtcNow))).ToList();
}

internal static class SequencePreview
{
    public static string Render(string prefix, string pattern, long value, DateTime now)
    {
        var tmp = NumberSequence.Create(Guid.Empty, "PREVIEW", prefix, pattern, SequenceReset.Never, value);
        return tmp.Next(now, "LE");
    }
}

[RequirePermission(Permissions.Settings.SequenceManage), TenantWide]
public sealed record SaveNumberSequenceCommand(string Code, string Prefix, string Pattern, SequenceReset Reset, long? StartAt) : ICommand<Guid>;

internal sealed class SaveNumberSequenceHandler(IRepository<NumberSequence> repo, ITenantContext tenant) : IRequestHandler<SaveNumberSequenceCommand, Guid>
{
    public async Task<Guid> Handle(SaveNumberSequenceCommand c, CancellationToken ct)
    {
        var code = c.Code.ToUpperInvariant();
        var seq = await repo.FirstOrDefaultAsync(new AdHocSpecification<NumberSequence>(s => s.Code == code), ct);
        if (seq is null) { seq = NumberSequence.Create(tenant.RequireTenantId(), code, c.Prefix, c.Pattern, c.Reset, c.StartAt ?? 1); await repo.AddAsync(seq, ct); }
        else seq.Update(c.Prefix, c.Pattern, c.Reset);
        return seq.Id;
    }
}

// ======================= Business rules =======================

public sealed record BusinessRuleDto(Guid Id, string Code, string Name, RuleCategory Category, string Expression, string? ResultExpression, string? Description, int Priority, bool IsActive);

[RequirePermission(Permissions.Settings.RuleManage)]
public sealed record ListBusinessRulesQuery(RuleCategory? Category) : IQuery<IReadOnlyList<BusinessRuleDto>>;

internal sealed class ListBusinessRulesHandler(IReadStore db) : IRequestHandler<ListBusinessRulesQuery, IReadOnlyList<BusinessRuleDto>>
{
    public async Task<IReadOnlyList<BusinessRuleDto>> Handle(ListBusinessRulesQuery q, CancellationToken ct)
    {
        var rules = db.Query<BusinessRuleDefinition>();
        if (q.Category is not null) rules = rules.Where(r => r.Category == q.Category);
        return await rules.OrderBy(r => r.Category).ThenBy(r => r.Priority)
            .Select(r => new BusinessRuleDto(r.Id, r.Code, r.Name, r.Category, r.Expression, r.ResultExpression, r.Description, r.Priority, r.IsActive)).ToListAsync(ct);
    }
}

[RequirePermission(Permissions.Settings.RuleManage), TenantWide]
public sealed record SaveBusinessRuleCommand(Guid? Id, string Code, string Name, RuleCategory Category, string Expression, string? ResultExpression, string? Description, int Priority,
    bool IsActive) : ICommand<Guid>;

public sealed class SaveBusinessRuleValidator : AbstractValidator<SaveBusinessRuleCommand>
{
    public SaveBusinessRuleValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Expression).NotEmpty().Must(e => ExpressionEvaluator.Validate(e) is null).WithMessage(x => ExpressionEvaluator.Validate(x.Expression) ?? "");
        RuleFor(x => x.ResultExpression).Must(e => ExpressionEvaluator.Validate(e!) is null).When(x => !string.IsNullOrWhiteSpace(x.ResultExpression)).WithMessage("Invalid result expression.");
    }
}

internal sealed class SaveBusinessRuleHandler(IRepository<BusinessRuleDefinition> repo, IReadStore db, ITenantContext tenant) : IRequestHandler<SaveBusinessRuleCommand, Guid>
{
    public async Task<Guid> Handle(SaveBusinessRuleCommand c, CancellationToken ct)
    {
        BusinessRuleDefinition rule;
        if (c.Id is null)
        {
            if (await db.Query<BusinessRuleDefinition>().AnyAsync(r => r.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Rule {c.Code} already exists.");
            rule = BusinessRuleDefinition.Create(tenant.RequireTenantId(), c.Code, c.Name, c.Category, c.Expression, c.ResultExpression, c.Description, c.Priority);
            await repo.AddAsync(rule, ct);
        }
        else rule = await repo.GetRequiredAsync(c.Id.Value, ct);
        rule.Update(c.Name, c.Expression, c.ResultExpression, c.Description, c.Priority, c.IsActive);
        return rule.Id;
    }
}

[RequirePermission(Permissions.Settings.RuleManage)]
public sealed record TestExpressionQuery(string Expression, Dictionary<string, JsonElement> Variables) : IQuery<ExpressionTestResult>;
public sealed record ExpressionTestResult(bool IsValid, string? Result, string? Error);

internal sealed class TestExpressionHandler(IExpressionEvaluator evaluator) : IRequestHandler<TestExpressionQuery, ExpressionTestResult>
{
    public Task<ExpressionTestResult> Handle(TestExpressionQuery q, CancellationToken ct)
    {
        if (ExpressionEvaluator.Validate(q.Expression) is { } err) return Task.FromResult(new ExpressionTestResult(false, null, err));
        var vars = q.Variables.ToDictionary(k => k.Key, v => v.Value.ValueKind switch
        {
            JsonValueKind.Number => (object?)v.Value.GetDecimal(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => v.Value.GetString(),
            _ => null
        }, StringComparer.OrdinalIgnoreCase);
        try { return Task.FromResult(new ExpressionTestResult(true, Convert.ToString(evaluator.Evaluate(q.Expression, vars), System.Globalization.CultureInfo.InvariantCulture), null)); }
        catch (DomainException ex) { return Task.FromResult(new ExpressionTestResult(false, null, ex.Message)); }
    }
}

// ======================= Templates =======================

public sealed record NotificationTemplateDto(Guid Id, string EventCode, NotificationChannel Channel, string Language, string? Subject, string Body, bool IsActive, bool IsSystem);

[RequirePermission(Permissions.Settings.TemplateManage)]
public sealed record ListNotificationTemplatesQuery(string? EventCode) : IQuery<IReadOnlyList<NotificationTemplateDto>>;

internal sealed class ListNotificationTemplatesHandler(IReadStore db) : IRequestHandler<ListNotificationTemplatesQuery, IReadOnlyList<NotificationTemplateDto>>
{
    public async Task<IReadOnlyList<NotificationTemplateDto>> Handle(ListNotificationTemplatesQuery q, CancellationToken ct)
    {
        var all = db.Query<NotificationTemplate>();
        if (q.EventCode is not null) all = all.Where(t => t.EventCode == q.EventCode);
        return (await all.ToListAsync(ct)).GroupBy(t => (t.EventCode, t.Channel, t.Language)).Select(g => g.OrderByDescending(t => t.TenantId.HasValue).First())
            .OrderBy(t => t.EventCode).ThenBy(t => t.Channel).ThenBy(t => t.Language)
            .Select(t => new NotificationTemplateDto(t.Id, t.EventCode, t.Channel, t.Language, t.Subject, t.Body, t.IsActive, t.TenantId is null)).ToList();
    }
}

[RequirePermission(Permissions.Settings.TemplateManage), TenantWide]
public sealed record SaveNotificationTemplateCommand(string EventCode, NotificationChannel Channel, string Language, string? Subject, string Body, bool IsActive) : ICommand<Guid>;

internal sealed class SaveNotificationTemplateHandler(IRepository<NotificationTemplate> repo, ITenantContext tenant, ICacheService cache) : IRequestHandler<SaveNotificationTemplateCommand, Guid>
{
    public async Task<Guid> Handle(SaveNotificationTemplateCommand c, CancellationToken ct)
    {
        var t = tenant.RequireTenantId();
        var tpl = await repo.FirstOrDefaultAsync(new AdHocSpecification<NotificationTemplate>(x => x.TenantId == t && x.EventCode == c.EventCode && x.Channel == c.Channel && x.Language == c.Language), ct);
        if (tpl is null) { tpl = NotificationTemplate.Create(t, c.EventCode, c.Channel, c.Language, c.Subject, c.Body); await repo.AddAsync(tpl, ct); }
        tpl.Update(c.Subject, c.Body, c.IsActive);
        await cache.RemoveByPrefixAsync($"t:{t}:tpl:", ct);
        return tpl.Id;
    }
}

[RequirePermission(Permissions.Settings.TemplateManage)]
public sealed record PreviewTemplateQuery(string Template, Dictionary<string, string> Data) : IQuery<string>;

internal sealed class PreviewTemplateHandler(ITemplateRenderer renderer) : IRequestHandler<PreviewTemplateQuery, string>
{
    public Task<string> Handle(PreviewTemplateQuery q, CancellationToken ct) => Task.FromResult(renderer.Render(q.Template, q.Data));
}

public sealed record DocumentTemplateDto(Guid Id, string Code, LocalizedText Name, string Category, string Language, string BodyHtml, IReadOnlyList<string> MergeFields,
    bool RequiresApproval, bool RequiresSignature, bool AvailableInEss, bool IsActive);

[Authenticated]
public sealed record ListDocumentTemplatesQuery(string? Category, bool EssOnly = false) : IQuery<IReadOnlyList<DocumentTemplateDto>>;

internal sealed class ListDocumentTemplatesHandler(IReadStore db, Common.Security.IAccessService access) : IRequestHandler<ListDocumentTemplatesQuery, IReadOnlyList<DocumentTemplateDto>>
{
    public async Task<IReadOnlyList<DocumentTemplateDto>> Handle(ListDocumentTemplatesQuery q, CancellationToken ct)
    {
        if (!q.EssOnly) await access.EnsurePermissionAsync(Permissions.Settings.TemplateManage, ct);
        var all = db.Query<DocumentTemplate>();
        if (q.Category is not null) all = all.Where(t => t.Category == q.Category);
        if (q.EssOnly) all = all.Where(t => t.AvailableInEss && t.IsActive);
        return (await all.OrderBy(t => t.Code).ToListAsync(ct)).Select(t => new DocumentTemplateDto(t.Id, t.Code, t.Name, t.Category, t.Language,
            q.EssOnly ? "" : t.BodyHtml, t.MergeFields, t.RequiresApproval, t.RequiresSignature, t.AvailableInEss, t.IsActive)).ToList();
    }
}

[RequirePermission(Permissions.Settings.TemplateManage), TenantWide]
public sealed record SaveDocumentTemplateCommand(Guid? Id, string Code, LocalizedText Name, string Category, string Language, string BodyHtml, bool RequiresApproval,
    bool RequiresSignature, bool AvailableInEss, bool IsActive) : ICommand<Guid>;

internal sealed class SaveDocumentTemplateHandler(IRepository<DocumentTemplate> repo, ITenantContext tenant) : IRequestHandler<SaveDocumentTemplateCommand, Guid>
{
    public async Task<Guid> Handle(SaveDocumentTemplateCommand c, CancellationToken ct)
    {
        var fields = TemplateFields.Extract(c.BodyHtml);
        DocumentTemplate t;
        if (c.Id is null) { t = DocumentTemplate.Create(tenant.RequireTenantId(), c.Code, c.Name, c.Category, c.Language, c.BodyHtml, fields); await repo.AddAsync(t, ct); }
        else t = await repo.GetRequiredAsync(c.Id.Value, ct);
        t.Update(c.Name, c.BodyHtml, fields, c.RequiresApproval, c.RequiresSignature, c.AvailableInEss, c.IsActive);
        return t.Id;
    }
}

public static class TemplateFields
{
    private static readonly System.Text.RegularExpressions.Regex Pattern = new(@"\{\{\s*([A-Za-z0-9_.]+)\s*\}\}", System.Text.RegularExpressions.RegexOptions.Compiled);
    public static IReadOnlyList<string> Extract(string body) => Pattern.Matches(body).Select(m => m.Groups[1].Value).Distinct().ToList();
}

// ======================= Branding & translations =======================

[RequirePermission(Permissions.Settings.BrandingManage), TenantWide]
public sealed record UpdateBrandingCommand(string? LogoUrl, string PrimaryColor, string AccentColor, string SidebarColor, string? LoginBackgroundUrl, string? LoginTagline, string Theme)
    : ICommand;

public sealed class UpdateBrandingValidator : AbstractValidator<UpdateBrandingCommand>
{
    public UpdateBrandingValidator()
    {
        RuleFor(x => x.PrimaryColor).Matches("^#[0-9A-Fa-f]{6}$");
        RuleFor(x => x.AccentColor).Matches("^#[0-9A-Fa-f]{6}$");
        RuleFor(x => x.SidebarColor).Matches("^#[0-9A-Fa-f]{6}$");
        RuleFor(x => x.Theme).Must(t => t is "light" or "dark" or "system");
        RuleFor(x => x.LoginTagline).MaximumLength(200);
    }
}

internal sealed class UpdateBrandingHandler(IRepository<Tenant> tenants, ITenantContext tenant, ICacheService cache) : IRequestHandler<UpdateBrandingCommand>
{
    public async Task Handle(UpdateBrandingCommand c, CancellationToken ct)
    {
        var t = await tenants.GetRequiredAsync(tenant.RequireTenantId(), ct);
        t.UpdateBranding(new Branding(c.LogoUrl, c.PrimaryColor, c.AccentColor, c.SidebarColor, c.LoginBackgroundUrl, c.LoginTagline, c.Theme));
        await cache.RemoveAsync($"tenant:sub:{t.Subdomain}", ct);
        await cache.RemoveAsync($"tenant:id:{t.Id}", ct);
    }
}

public sealed record PublicTenantInfo(string Name, string Subdomain, Branding Branding, string DefaultCulture, bool SsoEnabled);

/// <summary>Branding for the login page, resolved by subdomain before authentication.</summary>
[AllowAnonymousRequest, AllowWithoutTenant]
public sealed record GetPublicTenantInfoQuery(string Subdomain) : IQuery<PublicTenantInfo?>;

internal sealed class GetPublicTenantInfoHandler(IReadStore db, Common.Security.IFeatureGate features, ITenantContext tenantContext) : IRequestHandler<GetPublicTenantInfoQuery, PublicTenantInfo?>
{
    public async Task<PublicTenantInfo?> Handle(GetPublicTenantInfoQuery q, CancellationToken ct)
    {
        var sub = q.Subdomain.ToLowerInvariant();
        var t = await db.Query<Tenant>().FirstOrDefaultAsync(x => x.Subdomain == sub, ct) ?? throw new NotFoundException("Organisation", q.Subdomain);
        bool sso;
        using (tenantContext.BeginScope(t.Id)) sso = await features.IsModuleEnabledAsync(Modules.Sso, ct);
        return new PublicTenantInfo(t.Name, t.Subdomain, t.Branding, t.DefaultCulture, sso);
    }
}

[AllowWithoutTenant, AllowAnonymousRequest]
public sealed record GetTranslationOverridesQuery(string Language) : IQuery<IReadOnlyDictionary<string, string>>;

internal sealed class GetTranslationOverridesHandler(IReadStore db, ITenantContext tenant) : IRequestHandler<GetTranslationOverridesQuery, IReadOnlyDictionary<string, string>>
{
    public async Task<IReadOnlyDictionary<string, string>> Handle(GetTranslationOverridesQuery q, CancellationToken ct)
    {
        if (!tenant.HasTenant) return new Dictionary<string, string>();
        return await db.Query<TranslationOverride>().Where(t => t.Language == q.Language).ToDictionaryAsync(t => t.Key, t => t.Value, ct);
    }
}

[RequirePermission(Permissions.Settings.Manage), TenantWide]
public sealed record SaveTranslationOverridesCommand(string Language, IReadOnlyDictionary<string, string?> Values) : ICommand<int>;

internal sealed class SaveTranslationOverridesHandler(IRepository<TranslationOverride> repo, ITenantContext tenant) : IRequestHandler<SaveTranslationOverridesCommand, int>
{
    public async Task<int> Handle(SaveTranslationOverridesCommand c, CancellationToken ct)
    {
        var t = tenant.RequireTenantId();
        var keys = c.Values.Keys.ToList();
        var existing = (await repo.ListAsync(new AdHocSpecification<TranslationOverride>(x => x.Language == c.Language && keys.Contains(x.Key)), ct)).ToDictionary(x => x.Key);
        var changed = 0;
        foreach (var (key, value) in c.Values)
        {
            if (existing.TryGetValue(key, out var e))
            {
                if (string.IsNullOrEmpty(value)) repo.Remove(e); else e.Update(value);
            }
            else if (!string.IsNullOrEmpty(value)) await repo.AddAsync(TranslationOverride.Create(t, c.Language, key, value), ct);
            else continue;
            changed++;
        }
        return changed;
    }
}
