using System.Globalization;
using System.Text.Json.Nodes;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Application.Features.Leave;
using HCM.Application.Features.Notifications;
using HCM.Domain.Assets;
using HCM.Domain.Attendance;
using HCM.Domain.Dashboards;
using HCM.Domain.Employees;
using HCM.Domain.Leave;
using HCM.Domain.Notifications;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using HCM.Domain.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Dashboards;

public sealed record MetricContext(JsonNode? Config, JsonNode? GlobalFilters)
{
    public string? Global(string key) => GlobalFilters?[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrEmpty(s) ? s : null;
    public int Int(string key, int fallback) => Config?[key] is JsonValue v && v.TryGetValue<int>(out var i) ? i : fallback;
}

/// <summary>Built-in computed widget source (KPIs, trends, personal widgets).</summary>
public interface IDashboardMetric
{
    string Code { get; }
    string Name { get; }
    string Category { get; }
    string? Permission { get; }
    IReadOnlyList<WidgetType> SuggestedTypes { get; }
    Task<WidgetDataDto> GetAsync(MetricContext context, CancellationToken ct);
}

public static class DashboardMetricCatalog
{
    public static readonly IReadOnlySet<string> Codes = typeof(DashboardMetricCatalog).Assembly.GetTypes()
        .Where(t => typeof(IDashboardMetric).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface)
        .Select(t => t.GetField("MetricCode")?.GetRawConstantValue() as string)
        .Where(c => c is not null).Select(c => c!).ToHashSet();

    public static IEnumerable<Type> Types => typeof(DashboardMetricCatalog).Assembly.GetTypes()
        .Where(t => typeof(IDashboardMetric).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
}

/// <summary>Employees visible to the user for workforce metrics, narrowed by dashboard global filters.</summary>
internal sealed class ScopedEmployees(IReadStore db, IAccessService access)
{
    public async Task<IQueryable<Employee>> QueryAsync(MetricContext ctx, CancellationToken ct, bool includeDeleted = false)
    {
        var filter = await access.EmployeeFilterAsync(Permissions.Employees.View, ct);
        var q = (includeDeleted ? db.QueryIncludingDeleted<Employee>() : db.Query<Employee>()).Where(filter);
        if (Guid.TryParse(ctx.Global("legalEntityId"), out var le)) q = q.Where(e => e.LegalEntityId == le);
        if (Guid.TryParse(ctx.Global("departmentId"), out var d)) q = q.Where(e => e.DepartmentId == d);
        if (Guid.TryParse(ctx.Global("branchId"), out var b)) q = q.Where(e => e.BranchId == b);
        if (ctx.Global("country") is { } c) q = q.Where(e => e.CountryCode == c);
        return q;
    }
}

internal static class MonthLabels
{
    public static List<(DateOnly Start, DateOnly End, string Label)> Last(int months, DateOnly today)
    {
        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(-(months - 1));
        return Enumerable.Range(0, months).Select(i =>
        {
            var s = first.AddMonths(i);
            return (s, s.AddMonths(1).AddDays(-1), s.ToString("MMM yy", CultureInfo.InvariantCulture));
        }).ToList();
    }
}

// =========================== Personal (ESS) ===========================

internal sealed class MyLeaveBalanceMetric(ILeaveBalanceService balances, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "my.leave.balance";
    public string Code => MetricCode;
    public string Name => "My leave balance";
    public string Category => "Me";
    public string? Permission => null;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Donut, WidgetType.Bar, WidgetType.Table];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var list = (await balances.GetBalancesAsync(me, clock.TodayIn(user.TimeZone).Year, user.Culture, ct)).Where(b => b.IsBalanceTracked).ToList();
        return new WidgetDataDto("series", Labels: list.Select(b => b.Name).ToList(),
            Series: [new("Available", list.Select(b => b.Available).ToList()), new("Taken", list.Select(b => b.Taken).ToList())], Link: "/leave");
    }
}

internal sealed class MyAttendanceTodayMetric(IReadStore db, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "my.attendance.today";
    public string Code => MetricCode;
    public string Name => "My attendance today";
    public string Category => "Me";
    public string? Permission => null;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Kpi, WidgetType.QuickActions];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var today = clock.TodayIn(user.TimeZone);
        var r = await db.Query<AttendanceRecord>().Where(a => a.EmployeeId == me && a.WorkDate == today)
            .Select(a => new { a.Status, a.FirstInUtc, a.LastOutUtc, a.WorkedMinutes }).FirstOrDefaultAsync(ct);
        var rows = new List<IReadOnlyDictionary<string, object?>>
        {
            new Dictionary<string, object?>
            {
                ["status"] = r?.Status.ToString() ?? "NotPunched",
                ["firstIn"] = r?.FirstInUtc, ["lastOut"] = r?.LastOutUtc, ["workedMinutes"] = r?.WorkedMinutes ?? 0
            }
        };
        return new WidgetDataDto("kpi", Value: Math.Round((r?.WorkedMinutes ?? 0) / 60m, 1), Unit: "h", Rows: rows, Link: "/attendance");
    }
}

internal sealed class MyAttendanceWeekMetric(IReadStore db, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "my.attendance.week";
    public string Code => MetricCode;
    public string Name => "My hours this week";
    public string Category => "Me";
    public string? Permission => null;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Bar];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var today = clock.TodayIn(user.TimeZone);
        var from = today.AddDays(-6);
        var records = await db.Query<AttendanceRecord>().Where(a => a.EmployeeId == me && a.WorkDate >= from && a.WorkDate <= today)
            .Select(a => new { a.WorkDate, a.WorkedMinutes }).ToListAsync(ct);
        var days = Enumerable.Range(0, 7).Select(i => from.AddDays(i)).ToList();
        return new WidgetDataDto("series", Labels: days.Select(d => d.ToString("ddd", CultureInfo.InvariantCulture)).ToList(),
            Series: [new("Hours", days.Select(d => Math.Round(records.Where(r => r.WorkDate == d).Sum(r => r.WorkedMinutes) / 60m, 1)).ToList())], Link: "/attendance");
    }
}

internal sealed class MyLatestPayslipMetric(IReadStore db, ICurrentUser user) : IDashboardMetric
{
    public const string MetricCode = "my.payslip.latest";
    public string Code => MetricCode;
    public string Name => "My latest payslip";
    public string Category => "Me";
    public string? Permission => Permissions.Ess.PayslipView;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Kpi];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var slips = await (from p in db.Query<Payslip>()
                           join r in db.Query<PayrollRun>() on p.PayrollRunId equals r.Id
                           where p.EmployeeId == me && r.RunStatus == PayrollRunStatus.Published && !p.IsOnHold
                           orderby r.PayDate descending
                           select new { p.Id, p.NetPay, p.Currency, r.Year, r.Month }).Take(2).ToListAsync(ct);
        if (slips.Count == 0) return new WidgetDataDto("kpi", Value: null);
        return new WidgetDataDto("kpi", slips[0].NetPay, slips.Count > 1 ? slips[1].NetPay : null, slips[0].Currency,
            Labels: [$"{slips[0].Year}-{slips[0].Month:00}"], Link: $"/me/payslips/{slips[0].Id}");
    }
}

internal sealed class MyPendingRequestsMetric(IReadStore db, ICurrentUser user) : IDashboardMetric
{
    public const string MetricCode = "my.requests.pending";
    public string Code => MetricCode;
    public string Name => "My pending requests";
    public string Category => "Me";
    public string? Permission => null;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Kpi, WidgetType.List];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var rows = await db.Query<WorkflowInstance>().Where(i => i.InitiatorUserId == me && (i.Status == WorkflowStatus.InProgress || i.Status == WorkflowStatus.Returned))
            .OrderByDescending(i => i.SubmittedAt).Take(10)
            .Select(i => new { i.Id, i.SubjectTitle, i.SubjectType, Status = i.Status.ToString(), i.SubmittedAt }).ToListAsync(ct);
        return new WidgetDataDto("list", rows.Count, Rows: rows.Select(r => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
        {
            ["id"] = r.Id, ["title"] = r.SubjectTitle, ["type"] = r.SubjectType, ["status"] = r.Status, ["at"] = r.SubmittedAt, ["link"] = $"/requests/{r.Id}"
        }).ToList(), Link: "/requests");
    }
}

internal sealed class MyAssetsMetric(IReadStore db, ICurrentUser user) : IDashboardMetric
{
    public const string MetricCode = "my.assets";
    public string Code => MetricCode;
    public string Name => "My assets";
    public string Category => "Me";
    public string? Permission => null;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.List, WidgetType.Kpi];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var rows = await db.Query<Asset>().Where(a => a.CurrentEmployeeId == me).Select(a => new { a.Id, a.Tag, a.Name }).ToListAsync(ct);
        return new WidgetDataDto("list", rows.Count, Rows: rows.Select(r => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
            { ["id"] = r.Id, ["title"] = r.Name, ["subtitle"] = r.Tag, ["link"] = $"/assets/{r.Id}" }).ToList(), Link: "/me/assets");
    }
}

internal sealed class UpcomingHolidaysMetric(IReadStore db, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "my.holidays.upcoming";
    public string Code => MetricCode;
    public string Name => "Upcoming holidays";
    public string Category => "Me";
    public string? Permission => null;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.List, WidgetType.Calendar];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var emp = await db.Query<Employee>().Where(e => e.Id == me).Select(e => new { e.CountryCode, e.BranchId }).FirstAsync(ct);
        var calendarId = emp.BranchId is { } b ? await db.Query<Domain.Organization.Branch>().Where(x => x.Id == b).Select(x => x.HolidayCalendarId).FirstOrDefaultAsync(ct) : null;
        var today = clock.TodayIn(user.TimeZone);
        var calendars = db.Query<HolidayCalendar>().Where(c => calendarId != null ? c.Id == calendarId : c.CountryCode == emp.CountryCode && c.IsDefaultForCountry);
        var holidays = await calendars.SelectMany(c => c.Holidays).Where(h => h.Date >= today).OrderBy(h => h.Date).Take(ctx.Int("take", 5)).ToListAsync(ct);
        return new WidgetDataDto("list", holidays.Count, Rows: holidays.Select(h => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
            { ["title"] = h.Name.Resolve(user.Culture), ["date"] = h.Date.ToString("yyyy-MM-dd"), ["optional"] = h.IsOptional }).ToList(), Link: "/leave/holidays");
    }
}

internal sealed class ApprovalsPendingMetric(IReadStore db, ICurrentUser user) : IDashboardMetric
{
    public const string MetricCode = "approvals.pending";
    public string Code => MetricCode;
    public string Name => "Awaiting my approval";
    public string Category => "Me";
    public string? Permission => null;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Kpi, WidgetType.List];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var tasks = await (from t in db.Query<WorkflowTask>()
                           join i in db.Query<WorkflowInstance>() on t.WorkflowInstanceId equals i.Id
                           where t.AssigneeUserId == me && t.Status == WorkflowTaskStatus.Pending
                           orderby t.CreatedAt
                           select new { i.Id, i.SubjectTitle, i.SubjectType, t.DueAt }).Take(50).ToListAsync(ct);
        var overdue = tasks.Count(t => t.DueAt < DateTime.UtcNow);
        return new WidgetDataDto("list", tasks.Count, overdue, Rows: tasks.Take(ctx.Int("take", 8)).Select(t => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
            { ["id"] = t.Id, ["title"] = t.SubjectTitle, ["type"] = t.SubjectType, ["dueAt"] = t.DueAt, ["link"] = $"/approvals/{t.Id}" }).ToList(), Link: "/approvals");
    }
}

internal sealed class AnnouncementsMetric(IReadStore db, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "announcements";
    public string Code => MetricCode;
    public string Name => "Announcements";
    public string Category => "Company";
    public string? Permission => null;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Announcements];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var list = await AnnouncementQueries.VisibleAsync(db, user, now, ct);
        return new WidgetDataDto("list", list.Count, Rows: list.Take(ctx.Int("take", 5)).Select(a => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
            { ["id"] = a.Id, ["title"] = a.Title, ["body"] = a.Body, ["pinned"] = a.IsPinned, ["at"] = a.PublishAt, ["imageFileId"] = a.ImageFileId }).ToList(), Link: "/announcements");
    }
}

// =========================== Manager ===========================

internal sealed class TeamTodayMetric(IReadStore db, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "team.today";
    public string Code => MetricCode;
    public string Name => "My team today";
    public string Category => "Team";
    public string? Permission => null;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Donut, WidgetType.Table];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var today = clock.TodayIn(user.TimeZone);
        var team = await db.Query<Employee>().Where(e => e.ManagerId == me && e.Status != EmploymentStatus.Terminated).Select(e => new { e.Id, e.DisplayName, e.PhotoUrl }).ToListAsync(ct);
        var ids = team.Select(t => t.Id).ToList();
        var att = await db.Query<AttendanceRecord>().Where(a => ids.Contains(a.EmployeeId) && a.WorkDate == today).ToDictionaryAsync(a => a.EmployeeId, a => a.Status, ct);
        var onLeave = await db.Query<LeaveRequest>().Where(l => ids.Contains(l.EmployeeId) && l.Status == WorkflowStatus.Approved && l.StartDate <= today && l.EndDate >= today)
            .Select(l => l.EmployeeId).Distinct().ToListAsync(ct);
        string StatusOf(Guid id) => onLeave.Contains(id) ? "OnLeave" : att.TryGetValue(id, out var s) ? s.ToString() : "NotPunched";
        var groups = team.GroupBy(t => StatusOf(t.Id)).ToList();
        return new WidgetDataDto("series", team.Count, Labels: groups.Select(g => g.Key).ToList(), Series: [new("Employees", groups.Select(g => (decimal)g.Count()).ToList())],
            Rows: team.Select(t => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["id"] = t.Id, ["name"] = t.DisplayName, ["photo"] = t.PhotoUrl, ["status"] = StatusOf(t.Id) }).ToList(),
            Link: "/team");
    }
}

internal sealed class TeamLeaveCalendarMetric(IReadStore db, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "team.leave.upcoming";
    public string Code => MetricCode;
    public string Name => "Team leave (next 30 days)";
    public string Category => "Team";
    public string? Permission => null;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Calendar, WidgetType.List];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var today = clock.TodayIn(user.TimeZone);
        var until = today.AddDays(30);
        var rows = await (from l in db.Query<LeaveRequest>()
                          join e in db.Query<Employee>() on l.EmployeeId equals e.Id
                          join t in db.Query<LeaveType>() on l.LeaveTypeId equals t.Id
                          where e.ManagerId == me && l.Status == WorkflowStatus.Approved && l.EndDate >= today && l.StartDate <= until
                          orderby l.StartDate
                          select new { e.DisplayName, t.Name, t.Color, l.StartDate, l.EndDate, l.Days }).ToListAsync(ct);
        return new WidgetDataDto("list", rows.Count, Rows: rows.Select(r => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
        {
            ["title"] = r.DisplayName, ["subtitle"] = r.Name.Resolve(user.Culture), ["color"] = r.Color, ["start"] = r.StartDate.ToString("yyyy-MM-dd"), ["end"] = r.EndDate.ToString("yyyy-MM-dd"), ["days"] = r.Days
        }).ToList(), Link: "/leave/team-calendar");
    }
}

internal sealed class CelebrationsMetric(ScopedEmployees scoped, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "celebrations";
    public string Code => MetricCode;
    public string Name => "Birthdays & work anniversaries";
    public string Category => "Company";
    public string? Permission => null;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.List];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var today = clock.TodayIn(user.TimeZone);
        var month = today.Month;
        var q = await scoped.QueryAsync(ctx, ct);
        var people = await q.Where(e => e.Status != EmploymentStatus.Terminated && ((e.DateOfBirth != null && e.DateOfBirth.Value.Month == month) || e.HireDate.Month == month))
            .Select(e => new { e.Id, e.DisplayName, e.PhotoUrl, e.DateOfBirth, e.HireDate }).Take(200).ToListAsync(ct);
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        foreach (var p in people)
        {
            if (p.DateOfBirth?.Month == month)
                rows.Add(new Dictionary<string, object?> { ["id"] = p.Id, ["title"] = p.DisplayName, ["photo"] = p.PhotoUrl, ["kind"] = "birthday", ["day"] = p.DateOfBirth.Value.Day });
            if (p.HireDate.Month == month && p.HireDate.Year < today.Year)
                rows.Add(new Dictionary<string, object?> { ["id"] = p.Id, ["title"] = p.DisplayName, ["photo"] = p.PhotoUrl, ["kind"] = "anniversary", ["day"] = p.HireDate.Day, ["years"] = today.Year - p.HireDate.Year });
        }
        return new WidgetDataDto("list", rows.Count, Rows: rows.OrderBy(r => (int)r["day"]!).ToList());
    }
}

// =========================== HR / workforce ===========================

internal sealed class HeadcountMetric(ScopedEmployees scoped, IReadStore db, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "headcount.total";
    public string Code => MetricCode;
    public string Name => "Headcount";
    public string Category => "Workforce";
    public string? Permission => Permissions.Employees.View;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Kpi];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var today = clock.TodayIn(user.TimeZone);
        var monthAgo = today.AddMonths(-1);
        var q = await scoped.QueryAsync(ctx, ct, includeDeleted: false);
        var now = await q.CountAsync(e => e.HireDate <= today && (e.LastWorkingDate == null || e.LastWorkingDate >= today), ct);
        var before = await q.CountAsync(e => e.HireDate <= monthAgo && (e.LastWorkingDate == null || e.LastWorkingDate >= monthAgo), ct);
        return new WidgetDataDto("kpi", now, before, Link: "/employees");
    }
}

internal sealed class HeadcountTrendMetric(ScopedEmployees scoped, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "headcount.trend";
    public string Code => MetricCode;
    public string Name => "Headcount, joiners & leavers (12 months)";
    public string Category => "Workforce";
    public string? Permission => Permissions.Employees.View;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Line, WidgetType.Bar];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var months = MonthLabels.Last(ctx.Int("months", 12), clock.TodayIn(user.TimeZone));
        var q = await scoped.QueryAsync(ctx, ct);
        var first = months[0].Start;
        var people = await q.Where(e => e.LastWorkingDate == null || e.LastWorkingDate >= first).Select(e => new { e.HireDate, e.LastWorkingDate }).ToListAsync(ct);
        return new WidgetDataDto("series", Labels: months.Select(m => m.Label).ToList(), Series:
        [
            new("Headcount", months.Select(m => (decimal)people.Count(p => p.HireDate <= m.End && (p.LastWorkingDate == null || p.LastWorkingDate >= m.End))).ToList()),
            new("Joiners", months.Select(m => (decimal)people.Count(p => p.HireDate >= m.Start && p.HireDate <= m.End)).ToList()),
            new("Leavers", months.Select(m => (decimal)people.Count(p => p.LastWorkingDate >= m.Start && p.LastWorkingDate <= m.End)).ToList()),
        ], Link: "/reports?code=emp.joiners.trend");
    }
}

internal sealed class AttritionRateMetric(ScopedEmployees scoped, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "attrition.rate";
    public string Code => MetricCode;
    public string Name => "Attrition rate (12 months)";
    public string Category => "Workforce";
    public string? Permission => Permissions.Employees.View;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Kpi, WidgetType.Gauge];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var today = clock.TodayIn(user.TimeZone);
        var yearAgo = today.AddYears(-1);
        var q = await scoped.QueryAsync(ctx, ct);
        var people = await q.Where(e => e.LastWorkingDate == null || e.LastWorkingDate >= yearAgo).Select(e => new { e.HireDate, e.LastWorkingDate }).ToListAsync(ct);
        var leavers = people.Count(p => p.LastWorkingDate >= yearAgo && p.LastWorkingDate <= today);
        var start = people.Count(p => p.HireDate <= yearAgo);
        var end = people.Count(p => p.HireDate <= today && (p.LastWorkingDate == null || p.LastWorkingDate > today));
        var avg = (start + end) / 2m;
        return new WidgetDataDto("kpi", avg == 0 ? 0 : Math.Round(leavers / avg * 100, 1), Unit: "%", Link: "/reports?code=emp.attrition.trend");
    }
}

internal sealed class HeadcountByDepartmentMetric(ScopedEmployees scoped, IReadStore db) : IDashboardMetric
{
    public const string MetricCode = "headcount.department";
    public string Code => MetricCode;
    public string Name => "Headcount by department";
    public string Category => "Workforce";
    public string? Permission => Permissions.Employees.View;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Bar, WidgetType.Pie];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var q = await scoped.QueryAsync(ctx, ct);
        var rows = await (from e in q.Where(e => e.Status != EmploymentStatus.Terminated)
                          join d in db.Query<Domain.Organization.Department>() on e.DepartmentId equals d.Id
                          group e by d.Name into g
                          orderby g.Count() descending
                          select new { Name = g.Key, Count = g.Count() }).Take(ctx.Int("take", 12)).ToListAsync(ct);
        return new WidgetDataDto("series", Labels: rows.Select(r => r.Name).ToList(), Series: [new("Employees", rows.Select(r => (decimal)r.Count).ToList())]);
    }
}

internal sealed class GenderSplitMetric(ScopedEmployees scoped) : IDashboardMetric
{
    public const string MetricCode = "diversity.gender";
    public string Code => MetricCode;
    public string Name => "Gender split";
    public string Category => "Workforce";
    public string? Permission => Permissions.Employees.View;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Donut];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var q = await scoped.QueryAsync(ctx, ct);
        var rows = await q.Where(e => e.Status != EmploymentStatus.Terminated).GroupBy(e => e.Gender).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return new WidgetDataDto("series", Labels: rows.Select(r => r.Key.ToString()).ToList(), Series: [new("Employees", rows.Select(r => (decimal)r.Count).ToList())]);
    }
}

internal sealed class ComplianceAlertsMetric(ScopedEmployees scoped, IReadStore db, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "compliance.alerts";
    public string Code => MetricCode;
    public string Name => "Compliance alerts";
    public string Category => "Workforce";
    public string? Permission => Permissions.Employees.View;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.List, WidgetType.Kpi];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var today = clock.TodayIn(user.TimeZone);
        var in30 = today.AddDays(30);
        var q = await scoped.QueryAsync(ctx, ct);
        var ids = q.Select(e => e.Id);
        var docs = await db.Query<EmployeeDocument>().CountAsync(d => ids.Contains(d.EmployeeId) && d.ExpiryDate != null && d.ExpiryDate <= in30, ct);
        var probation = await q.CountAsync(e => e.ProbationEndDate != null && e.ConfirmationDate == null && e.ProbationEndDate <= in30 && e.Status == EmploymentStatus.Probation, ct);
        var contracts = await db.Query<EmploymentContract>().CountAsync(c => ids.Contains(c.EmployeeId) && c.EffectiveTo != null && c.EffectiveTo >= today && c.EffectiveTo <= in30, ct);
        var noBank = await q.CountAsync(e => e.Status != EmploymentStatus.Terminated && !e.BankAccounts.Any(), ct);
        var rows = new List<IReadOnlyDictionary<string, object?>>
        {
            new Dictionary<string, object?> { ["title"] = "Documents expiring ≤30 days", ["count"] = docs, ["link"] = "/reports?code=docs.expiring", ["severity"] = docs > 0 ? "warn" : "ok" },
            new Dictionary<string, object?> { ["title"] = "Probation ending ≤30 days", ["count"] = probation, ["link"] = "/reports?code=emp.probation", ["severity"] = probation > 0 ? "info" : "ok" },
            new Dictionary<string, object?> { ["title"] = "Contracts ending ≤30 days", ["count"] = contracts, ["link"] = "/reports?code=contracts.expiring", ["severity"] = contracts > 0 ? "warn" : "ok" },
            new Dictionary<string, object?> { ["title"] = "Employees without bank account", ["count"] = noBank, ["link"] = "/employees?filter=noBank", ["severity"] = noBank > 0 ? "danger" : "ok" },
        };
        return new WidgetDataDto("list", docs + probation + contracts + noBank, Rows: rows);
    }
}

// =========================== Leave & attendance ===========================

internal sealed class OnLeaveTodayMetric(ScopedEmployees scoped, IReadStore db, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "leave.today";
    public string Code => MetricCode;
    public string Name => "On leave today";
    public string Category => "Leave";
    public string? Permission => Permissions.Leave.RequestView;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Kpi, WidgetType.List];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var today = clock.TodayIn(user.TimeZone);
        var ids = (await scoped.QueryAsync(ctx, ct)).Select(e => e.Id);
        var rows = await (from l in db.Query<LeaveRequest>()
                          join e in db.Query<Employee>() on l.EmployeeId equals e.Id
                          join t in db.Query<LeaveType>() on l.LeaveTypeId equals t.Id
                          where ids.Contains(l.EmployeeId) && l.Status == WorkflowStatus.Approved && l.StartDate <= today && l.EndDate >= today
                          select new { e.Id, e.DisplayName, e.PhotoUrl, t.Name, l.EndDate }).Take(200).ToListAsync(ct);
        return new WidgetDataDto("list", rows.Count, Rows: rows.Select(r => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
            { ["id"] = r.Id, ["title"] = r.DisplayName, ["photo"] = r.PhotoUrl, ["subtitle"] = r.Name.Resolve(user.Culture), ["until"] = r.EndDate.ToString("yyyy-MM-dd") }).ToList(),
            Link: "/leave/team-calendar");
    }
}

internal sealed class AttendanceTodayMetric(ScopedEmployees scoped, IReadStore db, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "attendance.today";
    public string Code => MetricCode;
    public string Name => "Attendance today";
    public string Category => "Attendance";
    public string? Permission => Permissions.Attendance.View;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Donut, WidgetType.Kpi];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var today = clock.TodayIn(user.TimeZone);
        var q = await scoped.QueryAsync(ctx, ct);
        var ids = q.Where(e => e.Status != EmploymentStatus.Terminated).Select(e => e.Id);
        var total = await ids.CountAsync(ct);
        var byStatus = await db.Query<AttendanceRecord>().Where(a => ids.Contains(a.EmployeeId) && a.WorkDate == today)
            .GroupBy(a => a.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var recorded = byStatus.Sum(s => s.Count);
        var labels = byStatus.Select(s => s.Key.ToString()).Append("NotPunched").ToList();
        var values = byStatus.Select(s => (decimal)s.Count).Append(Math.Max(0, total - recorded)).ToList();
        var present = byStatus.Where(s => s.Key is AttendanceStatus.Present or AttendanceStatus.Late or AttendanceStatus.HalfDay).Sum(s => s.Count);
        return new WidgetDataDto("series", total == 0 ? 0 : Math.Round(present * 100m / total, 1), Unit: "%", Labels: labels, Series: [new("Employees", values)], Link: "/attendance/register");
    }
}

internal sealed class LateTrendMetric(ScopedEmployees scoped, IReadStore db, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "attendance.late.trend";
    public string Code => MetricCode;
    public string Name => "Late arrivals (30 days)";
    public string Category => "Attendance";
    public string? Permission => Permissions.Attendance.View;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Line, WidgetType.Heatmap];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var today = clock.TodayIn(user.TimeZone);
        var from = today.AddDays(-29);
        var ids = (await scoped.QueryAsync(ctx, ct)).Select(e => e.Id);
        var rows = await db.Query<AttendanceRecord>().Where(a => ids.Contains(a.EmployeeId) && a.WorkDate >= from && a.WorkDate <= today && a.LateMinutes > 0)
            .GroupBy(a => a.WorkDate).Select(g => new { Day = g.Key, Count = g.Count() }).ToListAsync(ct);
        var days = Enumerable.Range(0, 30).Select(i => from.AddDays(i)).ToList();
        return new WidgetDataDto("series", Labels: days.Select(d => d.ToString("dd MMM", CultureInfo.InvariantCulture)).ToList(),
            Series: [new("Late", days.Select(d => (decimal)(rows.FirstOrDefault(r => r.Day == d)?.Count ?? 0)).ToList())], Link: "/reports?code=att.late");
    }
}

// =========================== Payroll & assets ===========================

internal sealed class PayrollCostTrendMetric(IReadStore db, IAccessService access) : IDashboardMetric
{
    public const string MetricCode = "payroll.cost.trend";
    public string Code => MetricCode;
    public string Name => "Payroll cost (last 12 runs)";
    public string Category => "Payroll";
    public string? Permission => Permissions.Payroll.View;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Bar, WidgetType.Line];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        if (!await access.CanViewFieldAsync(Common.Security.MaskedFields.Salary, null, ct)) throw new Domain.Common.ForbiddenException("Salary data is restricted.");
        var runs = db.Query<PayrollRun>().Where(r => r.RunType == PayrollRunType.Regular && (r.RunStatus == PayrollRunStatus.Locked || r.RunStatus == PayrollRunStatus.Published));
        if (Guid.TryParse(ctx.Global("legalEntityId"), out var le)) runs = runs.Where(r => r.LegalEntityId == le);
        var rows = await runs.GroupBy(r => new { r.Year, r.Month, r.Currency })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.Currency, Gross = g.Sum(r => r.TotalGross), Net = g.Sum(r => r.TotalNet), Cost = g.Sum(r => r.TotalEmployerCost) })
            .OrderByDescending(r => r.Year).ThenByDescending(r => r.Month).Take(24).ToListAsync(ct);
        var currency = rows.GroupBy(r => r.Currency).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        var series = rows.Where(r => r.Currency == currency).OrderBy(r => r.Year).ThenBy(r => r.Month).TakeLast(12).ToList();
        return new WidgetDataDto("series", Unit: currency, Labels: series.Select(r => $"{r.Year}-{r.Month:00}").ToList(), Series:
        [
            new("Gross", series.Select(r => r.Gross).ToList()), new("Net", series.Select(r => r.Net).ToList()), new("Employer cost", series.Select(r => r.Cost).ToList())
        ], Link: "/payroll");
    }
}

internal sealed class PayrollStatusMetric(IReadStore db, ICurrentUser user, IClock clock) : IDashboardMetric
{
    public const string MetricCode = "payroll.status";
    public string Code => MetricCode;
    public string Name => "Current payroll status";
    public string Category => "Payroll";
    public string? Permission => Permissions.Payroll.View;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Table, WidgetType.List];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var today = clock.TodayIn(user.TimeZone);
        var rows = await (from r in db.Query<PayrollRun>()
                          join le in db.Query<Domain.Organization.LegalEntity>() on r.LegalEntityId equals le.Id
                          where r.Year == today.Year && r.Month == today.Month && r.RunStatus != PayrollRunStatus.Cancelled
                          select new { r.Id, le.Name, Status = r.RunStatus.ToString(), r.EmployeeCount, r.PayDate }).ToListAsync(ct);
        return new WidgetDataDto("list", rows.Count, Rows: rows.Select(r => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
            { ["id"] = r.Id, ["title"] = r.Name, ["status"] = r.Status, ["employees"] = r.EmployeeCount, ["payDate"] = r.PayDate.ToString("yyyy-MM-dd"), ["link"] = $"/payroll/runs/{r.Id}" }).ToList(),
            Link: "/payroll");
    }
}

internal sealed class AssetStatusMetric(IReadStore db) : IDashboardMetric
{
    public const string MetricCode = "assets.status";
    public string Code => MetricCode;
    public string Name => "Assets by status";
    public string Category => "Assets";
    public string? Permission => Permissions.Assets.View;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Donut, WidgetType.Kpi];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var rows = await db.Query<Asset>().Where(a => a.Status != AssetStatus.Disposed).GroupBy(a => a.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return new WidgetDataDto("series", rows.Sum(r => r.Count), Labels: rows.Select(r => r.Key.ToString()).ToList(), Series: [new("Assets", rows.Select(r => (decimal)r.Count).ToList())], Link: "/assets");
    }
}

internal sealed class WorkflowSlaMetric(IReadStore db) : IDashboardMetric
{
    public const string MetricCode = "workflow.sla";
    public string Code => MetricCode;
    public string Name => "Overdue approvals";
    public string Category => "Workflow";
    public string? Permission => Permissions.Workflow.ViewAll;
    public IReadOnlyList<WidgetType> SuggestedTypes => [WidgetType.Kpi, WidgetType.Bar];

    public async Task<WidgetDataDto> GetAsync(MetricContext ctx, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var rows = await (from t in db.Query<WorkflowTask>()
                          join i in db.Query<WorkflowInstance>() on t.WorkflowInstanceId equals i.Id
                          where t.Status == WorkflowTaskStatus.Pending
                          group t by i.SubjectType into g
                          select new { Type = g.Key, Open = g.Count(), Overdue = g.Count(t => t.DueAt != null && t.DueAt < now) }).ToListAsync(ct);
        return new WidgetDataDto("series", rows.Sum(r => r.Overdue), Labels: rows.Select(r => r.Type).ToList(),
            Series: [new("Open", rows.Select(r => (decimal)r.Open).ToList()), new("Overdue", rows.Select(r => (decimal)r.Overdue).ToList())], Link: "/reports?code=wf.pending");
    }
}
