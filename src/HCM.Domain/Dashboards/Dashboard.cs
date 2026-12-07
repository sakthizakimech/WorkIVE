using HCM.Domain.Common;

namespace HCM.Domain.Dashboards;

public enum WidgetType { Kpi = 0, Line = 1, Bar = 2, Pie = 3, Donut = 4, Heatmap = 5, Gauge = 6, Table = 7, Calendar = 8, OrgChart = 9, Map = 10, QuickActions = 11, Announcements = 12, List = 13 }

public sealed class DashboardWidget : TenantOptionalEntity
{
    private DashboardWidget() { }
    internal DashboardWidget(Guid? tenantId, WidgetType type, LocalizedText title, string? datasetCode, string configJson, int x, int y, int w, int h)
    {
        TenantId = tenantId; Type = type; Title = title; DatasetCode = datasetCode; ConfigJson = configJson; X = x; Y = y; W = w; H = h;
    }
    public Guid DashboardId { get; private set; }
    public WidgetType Type { get; private set; }
    public LocalizedText Title { get; private set; } = new();
    /// <summary>Report dataset code the widget queries (e.g. "headcount.trend").</summary>
    public string? DatasetCode { get; private set; }
    /// <summary>Filters, period, measures, drill-down route, colors (JSON).</summary>
    public string ConfigJson { get; private set; } = "{}";
    public int X { get; private set; }
    public int Y { get; private set; }
    public int W { get; private set; }
    public int H { get; private set; }
}

public sealed record WidgetInput(WidgetType Type, LocalizedText Title, string? DatasetCode, string ConfigJson, int X, int Y, int W, int H);

/// <summary>
/// Dashboard layout. OwnerUserId set = personal; otherwise an admin-published default targeted at roles/groups.
/// System templates have TenantId null.
/// </summary>
public sealed class Dashboard : TenantOptionalEntity, IAggregateRoot
{
    private readonly List<DashboardWidget> _widgets = [];
    private Dashboard() { }
    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public Guid? OwnerUserId { get; private set; }
    public bool IsPublished { get; private set; }
    /// <summary>Audience: persona codes (employee, manager, hr, payroll, attendance, asset, superadmin) or group codes.</summary>
    public List<string> Audience { get; private set; } = [];
    public int Priority { get; private set; }
    public string GlobalFiltersJson { get; private set; } = "{}";
    public IReadOnlyCollection<DashboardWidget> Widgets => _widgets.AsReadOnly();

    public static Dashboard Create(Guid? tenantId, string code, LocalizedText name, Guid? ownerUserId, IEnumerable<string>? audience = null, int priority = 0) =>
        new() { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 50).ToLowerInvariant(), Name = name, OwnerUserId = ownerUserId, Audience = audience?.ToList() ?? [], Priority = priority };

    public void SetLayout(IEnumerable<WidgetInput> widgets, string? globalFiltersJson = null)
    {
        var list = widgets.ToList();
        Rule.Ensure(list.Count <= 40, "too_many_widgets", "A dashboard can have at most 40 widgets.");
        Rule.Ensure(list.All(w => w.W is >= 1 and <= 12 && w.H is >= 1 and <= 20 && w.X >= 0 && w.Y >= 0 && w.X + w.W <= 12), "invalid_layout",
            "Widgets must fit a 12-column grid.");
        _widgets.Clear();
        foreach (var w in list) _widgets.Add(new DashboardWidget(TenantId, w.Type, w.Title, w.DatasetCode, w.ConfigJson, w.X, w.Y, w.W, w.H));
        if (globalFiltersJson is not null) GlobalFiltersJson = globalFiltersJson;
    }

    public void Publish(IEnumerable<string> audience, int priority)
    {
        Rule.Ensure(OwnerUserId is null, "personal_dashboard", "Personal dashboards cannot be published.");
        Audience = audience.ToList();
        Priority = priority;
        IsPublished = true;
    }

    public void Unpublish() => IsPublished = false;
    public void Rename(LocalizedText name) => Name = name;

    public Dashboard CloneFor(Guid tenantId, Guid? ownerUserId, string code)
    {
        var clone = Create(tenantId, code, Name, ownerUserId, Audience, Priority);
        clone.SetLayout(_widgets.Select(w => new WidgetInput(w.Type, w.Title, w.DatasetCode, w.ConfigJson, w.X, w.Y, w.W, w.H)), GlobalFiltersJson);
        return clone;
    }
}
