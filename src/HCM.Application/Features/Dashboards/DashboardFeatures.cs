using System.Text.Json;
using System.Text.Json.Nodes;
using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Security;
using HCM.Application.Features.Reporting;
using HCM.Domain.Common;
using HCM.Domain.Dashboards;
using HCM.Domain.Employees;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Dashboards;

public sealed record WidgetDto(Guid Id, WidgetType Type, LocalizedText Title, string? DatasetCode, JsonNode? Config, int X, int Y, int W, int H);
public sealed record DashboardDto(Guid Id, string Code, LocalizedText Name, bool IsPersonal, bool IsPublished, bool IsSystem, IReadOnlyList<string> Audience, int Priority,
    JsonNode? GlobalFilters, IReadOnlyList<WidgetDto> Widgets);
public sealed record DashboardSummaryDto(Guid Id, string Code, string Name, bool IsPersonal, bool IsPublished, bool IsSystem);

internal static class DashboardMapping
{
    public static DashboardDto ToDto(this Dashboard d) => new(d.Id, d.Code, d.Name, d.OwnerUserId is not null, d.IsPublished, d.TenantId is null, d.Audience, d.Priority,
        Parse(d.GlobalFiltersJson), d.Widgets.Select(w => new WidgetDto(w.Id, w.Type, w.Title, w.DatasetCode, Parse(w.ConfigJson), w.X, w.Y, w.W, w.H)).ToList());

    private static JsonNode? Parse(string json)
    {
        try { return JsonNode.Parse(json); }
        catch (JsonException) { return null; }
    }
}

/// <summary>Personas drive which published dashboards a user receives.</summary>
public interface IPersonaResolver
{
    Task<IReadOnlyCollection<string>> GetPersonasAsync(CancellationToken ct);
}

internal sealed class PersonaResolver(IAccessService access, IReadStore db, ICurrentUser user) : IPersonaResolver
{
    public async Task<IReadOnlyCollection<string>> GetPersonasAsync(CancellationToken ct)
    {
        var acc = await access.GetAsync(ct);
        var personas = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "employee" };
        if (user.EmployeeId is { } me && await db.Query<Employee>().AnyAsync(e => e.ManagerId == me && e.Status != EmploymentStatus.Terminated, ct)) personas.Add("manager");
        if (acc.Has(Permissions.Employees.Create) || acc.Has(Permissions.Employees.Edit)) personas.Add("hr");
        if (acc.Has(Permissions.Payroll.Run)) personas.Add("payroll");
        if (acc.Has(Permissions.Attendance.Edit) || acc.Has(Permissions.Attendance.RosterManage)) personas.Add("attendance");
        if (acc.Has(Permissions.Assets.Manage)) personas.Add("asset");
        if (acc.IsTenantAdmin) personas.Add("admin");
        foreach (var g in acc.GroupCodes) personas.Add(g);
        return personas;
    }
}

[RequirePermission(Permissions.Dashboards.View), RequireModule(Modules.Dashboards)]
public sealed record ListMyDashboardsQuery : IQuery<IReadOnlyList<DashboardSummaryDto>>;

internal sealed class ListMyDashboardsHandler(IReadStore db, ICurrentUser user, IPersonaResolver personas) : IRequestHandler<ListMyDashboardsQuery, IReadOnlyList<DashboardSummaryDto>>
{
    public async Task<IReadOnlyList<DashboardSummaryDto>> Handle(ListMyDashboardsQuery q, CancellationToken ct) =>
        (await DashboardQueries.AvailableAsync(db, user, personas, ct)).Select(d => new DashboardSummaryDto(d.Id, d.Code, d.Name.Resolve(user.Culture), d.OwnerUserId is not null, d.IsPublished,
            d.TenantId is null)).ToList();
}

internal static class DashboardQueries
{
    /// <summary>Personal dashboards first, then published tenant dashboards and system templates targeted at the user's personas (tenant copy beats system by code).</summary>
    public static async Task<IReadOnlyList<Dashboard>> AvailableAsync(IReadStore db, ICurrentUser user, IPersonaResolver personas, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var mine = await personas.GetPersonasAsync(ct);
        var all = await db.Query<Dashboard>().Include(d => d.Widgets).Where(d => d.OwnerUserId == me || (d.OwnerUserId == null && (d.IsPublished || d.TenantId == null))).ToListAsync(ct);
        var personal = all.Where(d => d.OwnerUserId == me).OrderBy(d => d.Priority).ToList();
        var shared = all.Where(d => d.OwnerUserId is null && (d.Audience.Count == 0 || d.Audience.Any(mine.Contains)))
            .GroupBy(d => d.Code).Select(g => g.OrderByDescending(d => d.TenantId.HasValue).First())
            .Where(d => personal.All(p => p.Code != d.Code))
            .OrderByDescending(d => d.Priority).ToList();
        return personal.Concat(shared).ToList();
    }
}

[RequirePermission(Permissions.Dashboards.View), RequireModule(Modules.Dashboards)]
public sealed record GetDashboardQuery(string CodeOrId) : IQuery<DashboardDto>;

internal sealed class GetDashboardHandler(IReadStore db, ICurrentUser user, IPersonaResolver personas, IAccessService access) : IRequestHandler<GetDashboardQuery, DashboardDto>
{
    public async Task<DashboardDto> Handle(GetDashboardQuery q, CancellationToken ct)
    {
        var available = await DashboardQueries.AvailableAsync(db, user, personas, ct);
        var d = Guid.TryParse(q.CodeOrId, out var id) ? available.FirstOrDefault(x => x.Id == id) : available.FirstOrDefault(x => x.Code == q.CodeOrId.ToLowerInvariant());
        if (d is null && Guid.TryParse(q.CodeOrId, out id) && await access.HasPermissionAsync(Permissions.Dashboards.Publish, ct))
            d = await db.Query<Dashboard>().Include(x => x.Widgets).FirstOrDefaultAsync(x => x.Id == id && x.OwnerUserId == null, ct);
        return (d ?? throw new NotFoundException("Dashboard", q.CodeOrId)).ToDto();
    }
}

public sealed record SaveDashboardCommandBase(string Code, LocalizedText Name, IReadOnlyList<WidgetInputDto> Widgets, JsonNode? GlobalFilters);
public sealed record WidgetInputDto(WidgetType Type, LocalizedText Title, string? DatasetCode, JsonNode? Config, int X, int Y, int W, int H);

/// <summary>Saves the user's personal layout (drag/drop/resize). Editing a shared dashboard creates a personal copy with the same code.</summary>
[RequirePermission(Permissions.Dashboards.Customize), RequireModule(Modules.Dashboards)]
public sealed record SaveMyDashboardCommand(string Code, LocalizedText Name, IReadOnlyList<WidgetInputDto> Widgets, JsonNode? GlobalFilters) : ICommand<Guid>;

public sealed class SaveMyDashboardValidator : AbstractValidator<SaveMyDashboardCommand>
{
    public SaveMyDashboardValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50).Matches("^[a-z0-9._-]+$");
        RuleFor(x => x.Widgets.Count).LessThanOrEqualTo(40);
        RuleForEach(x => x.Widgets).Must(w => w.DatasetCode is null || WidgetSources.IsKnown(w.DatasetCode)).WithMessage("Unknown widget data source.");
    }
}

internal sealed class SaveMyDashboardHandler(IRepository<Dashboard> repo, ICurrentUser user, ITenantContext tenant) : IRequestHandler<SaveMyDashboardCommand, Guid>
{
    public async Task<Guid> Handle(SaveMyDashboardCommand c, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var code = c.Code.ToLowerInvariant();
        var d = await repo.FirstOrDefaultAsync(new AdHocSpecification<Dashboard>(x => x.OwnerUserId == me && x.Code == code, false, nameof(Dashboard.Widgets)), ct);
        if (d is null) { d = Dashboard.Create(tenant.RequireTenantId(), code, c.Name, me); await repo.AddAsync(d, ct); }
        else d.Rename(c.Name);
        d.SetLayout(c.Widgets.Select(ToInput), c.GlobalFilters?.ToJsonString());
        return d.Id;
    }

    internal static WidgetInput ToInput(WidgetInputDto w) => new(w.Type, w.Title, w.DatasetCode, w.Config?.ToJsonString() ?? "{}", w.X, w.Y, w.W, w.H);
}

/// <summary>Reverts the user's personal copy back to the shared/system dashboard.</summary>
[RequirePermission(Permissions.Dashboards.Customize), RequireModule(Modules.Dashboards)]
public sealed record ResetMyDashboardCommand(string Code) : ICommand;

internal sealed class ResetMyDashboardHandler(IRepository<Dashboard> repo, ICurrentUser user) : IRequestHandler<ResetMyDashboardCommand>
{
    public async Task Handle(ResetMyDashboardCommand c, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var d = await repo.FirstOrDefaultAsync(new AdHocSpecification<Dashboard>(x => x.OwnerUserId == me && x.Code == c.Code.ToLowerInvariant()), ct);
        if (d is not null) repo.Remove(d);
    }
}

/// <summary>Admin: create/update a tenant dashboard and publish it to personas or groups.</summary>
[RequirePermission(Permissions.Dashboards.Publish), RequireModule(Modules.Dashboards)]
public sealed record PublishDashboardCommand(string Code, LocalizedText Name, IReadOnlyList<WidgetInputDto> Widgets, JsonNode? GlobalFilters, IReadOnlyList<string> Audience, int Priority,
    bool Publish) : ICommand<Guid>;

internal sealed class PublishDashboardHandler(IRepository<Dashboard> repo, ITenantContext tenant) : IRequestHandler<PublishDashboardCommand, Guid>
{
    public async Task<Guid> Handle(PublishDashboardCommand c, CancellationToken ct)
    {
        var t = tenant.RequireTenantId();
        var code = c.Code.ToLowerInvariant();
        var d = await repo.FirstOrDefaultAsync(new AdHocSpecification<Dashboard>(x => x.TenantId == t && x.OwnerUserId == null && x.Code == code, false, nameof(Dashboard.Widgets)), ct);
        if (d is null) { d = Dashboard.Create(t, code, c.Name, null, c.Audience, c.Priority); await repo.AddAsync(d, ct); }
        else d.Rename(c.Name);
        if (c.Widgets.Any(w => w.DatasetCode is not null && !WidgetSources.IsKnown(w.DatasetCode))) throw new DomainException("Unknown widget data source.", "unknown_source");
        d.SetLayout(c.Widgets.Select(SaveMyDashboardHandler.ToInput), c.GlobalFilters?.ToJsonString());
        if (c.Publish) d.Publish(c.Audience, c.Priority); else d.Unpublish();
        return d.Id;
    }
}

[RequirePermission(Permissions.Dashboards.Publish), RequireModule(Modules.Dashboards)]
public sealed record ListManagedDashboardsQuery : IQuery<IReadOnlyList<DashboardDto>>;

internal sealed class ListManagedDashboardsHandler(IReadStore db) : IRequestHandler<ListManagedDashboardsQuery, IReadOnlyList<DashboardDto>>
{
    public async Task<IReadOnlyList<DashboardDto>> Handle(ListManagedDashboardsQuery q, CancellationToken ct) =>
        (await db.Query<Dashboard>().Include(d => d.Widgets).Where(d => d.OwnerUserId == null).OrderBy(d => d.Code).ToListAsync(ct)).Select(d => d.ToDto()).ToList();
}

[RequirePermission(Permissions.Dashboards.Publish), RequireModule(Modules.Dashboards)]
public sealed record DeleteDashboardCommand(Guid Id) : ICommand;

internal sealed class DeleteDashboardHandler(IRepository<Dashboard> repo) : IRequestHandler<DeleteDashboardCommand>
{
    public async Task Handle(DeleteDashboardCommand c, CancellationToken ct)
    {
        var d = await repo.GetRequiredAsync(c.Id, ct);
        if (d.TenantId is null) throw new ForbiddenException("System templates cannot be deleted.");
        repo.Remove(d);
    }
}

// ---------- Widget data ----------

public sealed record SeriesDto(string Name, IReadOnlyList<decimal> Data);
public sealed record WidgetDataDto(string Kind, decimal? Value = null, decimal? PreviousValue = null, string? Unit = null, IReadOnlyList<string>? Labels = null,
    IReadOnlyList<SeriesDto>? Series = null, IReadOnlyList<ReportColumnMeta>? Columns = null, IReadOnlyList<IReadOnlyDictionary<string, object?>>? Rows = null, string? Link = null);

public sealed record WidgetSourceDto(string Code, string Name, string Category, IReadOnlyList<WidgetType> SuggestedTypes);

[RequirePermission(Permissions.Dashboards.View), RequireModule(Modules.Dashboards)]
public sealed record ListWidgetSourcesQuery : IQuery<IReadOnlyList<WidgetSourceDto>>;

internal sealed class ListWidgetSourcesHandler(IEnumerable<IDashboardMetric> metrics, IAccessService access) : IRequestHandler<ListWidgetSourcesQuery, IReadOnlyList<WidgetSourceDto>>
{
    public async Task<IReadOnlyList<WidgetSourceDto>> Handle(ListWidgetSourcesQuery q, CancellationToken ct)
    {
        var result = new List<WidgetSourceDto>();
        foreach (var m in metrics)
            if (m.Permission is null || await access.HasPermissionAsync(m.Permission, ct))
                result.Add(new WidgetSourceDto($"metric:{m.Code}", m.Name, m.Category, m.SuggestedTypes));
        foreach (var ds in DatasetCatalog.All)
            if (await access.HasPermissionAsync(ds.Permission, ct))
                result.Add(new WidgetSourceDto($"report:{ds.Code}", ds.Name, "Report datasets", [WidgetType.Bar, WidgetType.Line, WidgetType.Pie, WidgetType.Table, WidgetType.Kpi]));
        return result;
    }
}

public static class WidgetSources
{
    public static bool IsKnown(string code) =>
        code.StartsWith("metric:", StringComparison.Ordinal) && DashboardMetricCatalog.Codes.Contains(code[7..])
        || code.StartsWith("report:", StringComparison.Ordinal) && DatasetCatalog.Find(code[7..]) is not null;
}

/// <summary>Loads data for one widget. Report-backed widgets carry a <see cref="ReportSpec"/> under <c>config.spec</c>.</summary>
[RequirePermission(Permissions.Dashboards.View), RequireModule(Modules.Dashboards)]
public sealed record GetWidgetDataQuery(string Source, JsonNode? Config, JsonNode? GlobalFilters) : IQuery<WidgetDataDto>;

internal sealed class GetWidgetDataHandler(IEnumerable<IDashboardMetric> metrics, IReportEngine engine, IAccessService access) : IRequestHandler<GetWidgetDataQuery, WidgetDataDto>
{
    public async Task<WidgetDataDto> Handle(GetWidgetDataQuery q, CancellationToken ct)
    {
        if (q.Source.StartsWith("metric:", StringComparison.Ordinal))
        {
            var metric = metrics.FirstOrDefault(m => m.Code == q.Source[7..]) ?? throw new NotFoundException("Widget source", q.Source);
            if (metric.Permission is not null) await access.EnsurePermissionAsync(metric.Permission, ct);
            return await metric.GetAsync(new MetricContext(q.Config, q.GlobalFilters), ct);
        }
        if (q.Source.StartsWith("report:", StringComparison.Ordinal))
        {
            var specNode = q.Config?["spec"] ?? throw new DomainException("Report widgets need a 'spec' in their configuration.", "widget_spec");
            var spec = specNode.Deserialize<ReportSpec>(ReportSpec.Json) ?? throw new DomainException("Invalid widget spec.", "widget_spec");
            var extra = GlobalFilterTranslator.ToFilters(q.Source[7..], q.GlobalFilters);
            var result = await engine.RunAsync(q.Source[7..], spec with { Limit = Math.Min(spec.Limit ?? 500, 500) }, new ReportRunOptions(1, 500, extra), ct);
            return ToWidgetData(result, spec);
        }
        throw new NotFoundException("Widget source", q.Source);
    }

    private static WidgetDataDto ToWidgetData(ReportResult result, ReportSpec spec)
    {
        // Single numeric cell -> KPI; first column as labels + numeric columns as series -> chart; otherwise table.
        var numeric = result.Columns.Where(c => c.DataType is "Number" or "Money").ToList();
        if (result.Rows.Count == 1 && result.Columns.Count == 1 && numeric.Count == 1)
            return new WidgetDataDto("kpi", ToDec(result.Rows[0][numeric[0].Key]));
        if (spec.Chart is not null && result.Columns.Count >= 2 && numeric.Count >= 1)
        {
            var labelKey = spec.Chart.X ?? result.Columns[0].Key;
            var seriesKeys = spec.Chart.Y is { Count: > 0 } y ? y : numeric.Select(n => n.Key).ToList();
            return new WidgetDataDto("series", Labels: result.Rows.Select(r => Convert.ToString(r.GetValueOrDefault(labelKey), System.Globalization.CultureInfo.InvariantCulture) ?? "").ToList(),
                Series: seriesKeys.Select(k => new SeriesDto(result.Columns.FirstOrDefault(c => c.Key == k)?.Label ?? k, result.Rows.Select(r => ToDec(r.GetValueOrDefault(k)) ?? 0).ToList())).ToList());
        }
        return new WidgetDataDto("table", Columns: result.Columns, Rows: result.Rows);
    }

    private static decimal? ToDec(object? v) => v is null ? null : Convert.ToDecimal(v, System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Maps dashboard global filters (legalEntity, department, branch, country, from/to) onto dataset fields when present.</summary>
internal static class GlobalFilterTranslator
{
    public static IReadOnlyList<ReportFilter> ToFilters(string datasetCode, JsonNode? filters)
    {
        if (filters is not JsonObject obj) return [];
        var ds = DatasetCatalog.Get(datasetCode);
        var list = new List<ReportFilter>();
        foreach (var key in new[] { "legalEntity", "department", "branch", "country" })
            if (obj[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrEmpty(s) && ds.Field(key) is not null)
                list.Add(new ReportFilter(key, FilterOp.Eq, JsonSerializer.SerializeToElement(s)));
        if (ds.DefaultDateField is { } dateField && obj["from"] is JsonValue f && obj["to"] is JsonValue t && f.TryGetValue<string>(out var from) && t.TryGetValue<string>(out var to))
            list.Add(new ReportFilter(dateField, FilterOp.Between, JsonSerializer.SerializeToElement(from), JsonSerializer.SerializeToElement(to)));
        return list;
    }
}
