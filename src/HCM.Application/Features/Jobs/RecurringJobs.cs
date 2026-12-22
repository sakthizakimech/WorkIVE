using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Attendance;
using HCM.Application.Features.Leave;
using HCM.Application.Features.Privacy;
using HCM.Application.Features.Tenancy;
using HCM.Application.Features.Workflow;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HCM.Application.Features.Jobs;

/// <summary>
/// Platform-wide recurring work. Each tenant runs in its own DI scope (fresh DbContext, tenant scope and a system identity
/// with tenant-admin rights) so one tenant's failure or data volume never affects another.
/// </summary>
public sealed class RecurringJobs(IServiceScopeFactory scopes, IReadStore db, ILogger<RecurringJobs> logger)
{
    public static readonly Guid SystemUserId = new("00000000-0000-0000-0000-00000000005e");

    /// <summary>Registers every recurring job (called once at startup by the host).</summary>
    public static void Register(IBackgroundJobs jobs)
    {
        jobs.Recurring<RecurringJobs>("workflow-sla", j => j.WorkflowSlaAsync(CancellationToken.None), "*/15 * * * *");
        jobs.Recurring<RecurringJobs>("attendance-daily", j => j.DailyAttendanceAsync(CancellationToken.None), "15 * * * *");
        jobs.Recurring<RecurringJobs>("job-changes", j => j.ScheduledJobChangesAsync(CancellationToken.None), "5 * * * *");
        jobs.Recurring<RecurringJobs>("leaver-access", j => j.LeaverAccessAsync(CancellationToken.None), "10 * * * *");
        jobs.Recurring<RecurringJobs>("document-expiry", j => j.DocumentExpiryAsync(CancellationToken.None), "0 5 * * *");
        jobs.Recurring<RecurringJobs>("leave-accrual", j => j.MonthlyLeaveAccrualAsync(CancellationToken.None), "30 0 1 * *");
        jobs.Recurring<RecurringJobs>("leave-carry-forward", j => j.YearEndCarryForwardAsync(CancellationToken.None), "0 1 1 1 *");
        jobs.Recurring<RecurringJobs>("leave-carry-expiry", j => j.CarryForwardExpiryAsync(CancellationToken.None), "45 1 * * *");
        jobs.Recurring<DataRetentionJob>("data-retention", j => j.RunAllAsync(CancellationToken.None), "0 3 * * *");
        jobs.Recurring<BillingJob>("billing", j => j.RunAsync(CancellationToken.None), "0 4 * * *");
    }

    public Task WorkflowSlaAsync(CancellationToken ct) =>
        ForEachTenantAsync("workflow-sla", async (sp, t) => await sp.GetRequiredService<IWorkflowEngine>().ProcessSlaAsync(ct), ct);

    /// <summary>Runs hourly; processes "yesterday" for tenants where it is now between 01:00 and 02:00 local time.</summary>
    public Task DailyAttendanceAsync(CancellationToken ct) =>
        ForEachTenantAsync("attendance-daily", async (sp, t) =>
        {
            var clock = sp.GetRequiredService<IClock>();
            var local = clock.ToLocal(clock.UtcNow, t.TimeZone);
            if (local.Hour != 1) return;
            await sp.GetRequiredService<ISender>().Send(new ProcessDailyAttendanceCommand(DateOnly.FromDateTime(local).AddDays(-1)), ct);
        }, ct, requireModule: Modules.Attendance);

    /// <summary>Hourly: applies transfers, promotions and manager changes once their effective date arrives in the tenant's time zone.</summary>
    public Task ScheduledJobChangesAsync(CancellationToken ct) =>
        ForEachTenantAsync("job-changes", async (sp, t) =>
        {
            var today = sp.GetRequiredService<IClock>().TodayIn(t.TimeZone);
            await sp.GetRequiredService<ISender>().Send(new Employees.ApplyScheduledJobChangesCommand(today), ct);
        }, ct, requireModule: Modules.Employees);

    /// <summary>Hourly: closes the sign-in of employees whose last working day has passed in the tenant's time zone.</summary>
    public Task LeaverAccessAsync(CancellationToken ct) =>
        ForEachTenantAsync("leaver-access", async (sp, t) =>
            await sp.GetRequiredService<ISender>().Send(new Employees.RevokeLeaverAccessCommand(sp.GetRequiredService<IClock>().TodayIn(t.TimeZone)), ct), ct, requireModule: Modules.Employees);

    public Task MonthlyLeaveAccrualAsync(CancellationToken ct) =>
        ForEachTenantAsync("leave-accrual", async (sp, t) =>
        {
            var prev = DateTime.UtcNow.AddMonths(-1);
            await sp.GetRequiredService<ISender>().Send(new RunLeaveAccrualCommand(prev.Year, prev.Month), ct);
        }, ct, requireModule: Modules.Leave);

    public Task YearEndCarryForwardAsync(CancellationToken ct) =>
        ForEachTenantAsync("leave-carry-forward", (sp, t) => sp.GetRequiredService<ISender>().Send(new RunYearEndCarryForwardCommand(DateTime.UtcNow.Year - 1), ct), ct,
            requireModule: Modules.Leave);

    public Task CarryForwardExpiryAsync(CancellationToken ct) =>
        ForEachTenantAsync("leave-carry-expiry", (sp, t) => sp.GetRequiredService<ISender>().Send(new ExpireCarryForwardCommand(DateOnly.FromDateTime(DateTime.UtcNow)), ct), ct,
            requireModule: Modules.Leave);

    /// <summary>Reminds employees and HR about documents (passport, visa, Emirates ID…) on the configured days before expiry.</summary>
    public Task DocumentExpiryAsync(CancellationToken ct) =>
        ForEachTenantAsync("document-expiry", async (sp, t) =>
        {
            var store = sp.GetRequiredService<IReadStore>();
            var settings = await sp.GetRequiredService<ISettingsProvider<EmployeeSettings>>().GetAsync(null, ct);
            var users = sp.GetRequiredService<IUserDirectory>();
            var notifications = sp.GetRequiredService<INotificationService>();
            var clock = sp.GetRequiredService<IClock>();
            var today = clock.TodayIn(t.TimeZone);
            var reminders = settings.DocumentExpiryReminderDays.Append(0).Distinct().ToHashSet();
            var horizon = today.AddDays(reminders.Max());
            var docs = await (from d in store.Query<EmployeeDocument>().AsTracking()
                              join e in store.Query<Employee>() on d.EmployeeId equals e.Id
                              where d.ExpiryDate != null && d.ExpiryDate <= horizon && d.ExpiryDate >= today && e.Status != EmploymentStatus.Terminated
                              select new { Doc = d, e.DisplayName }).ToListAsync(ct);
            var due = docs.Where(x => reminders.Contains(x.Doc.ExpiryDate!.Value.DayNumber - today.DayNumber) && x.Doc.LastExpiryAlertOn != today).ToList();
            if (due.Count == 0) return;
            var hr = await store.Query<UserGroupMember>()
                .Where(m => store.Query<UserGroup>().Any(g => g.Id == m.UserGroupId && g.Permissions.Any(p => p.PermissionCode == Permissions.Employees.DocumentManage)))
                .Select(m => m.UserId).Distinct().Take(50).ToListAsync(ct);
            var owners = await users.UserIdsByEmployeeAsync(due.Select(x => x.Doc.EmployeeId).Distinct(), ct);
            foreach (var x in due)
            {
                var days = x.Doc.ExpiryDate!.Value.DayNumber - today.DayNumber;
                var data = new Dictionary<string, string>
                {
                    ["employee"] = x.DisplayName, ["document"] = x.Doc.DocumentType, ["expiry"] = x.Doc.ExpiryDate.Value.ToString("yyyy-MM-dd"), ["days"] = days.ToString()
                };
                var recipients = hr.ToList();
                if (owners.TryGetValue(x.Doc.EmployeeId, out var owner)) recipients.Add(owner);
                await notifications.NotifyAsync(new NotificationRequest(t.Id, recipients.Distinct().ToList(), "employee.document.expiring", data,
                    $"/employees/{x.Doc.EmployeeId}?tab=documents"), ct);
                x.Doc.MarkAlerted(today);
            }
        }, ct, requireModule: Modules.Employees);

    private sealed record TenantInfo(Guid Id, string TimeZone, string Culture);

    private async Task ForEachTenantAsync(string job, Func<IServiceProvider, TenantInfo, Task> work, CancellationToken ct, string? requireModule = null)
    {
        var tenants = await db.Query<Tenant>()
            .Where(t => t.Status == TenantStatus.Active || t.Status == TenantStatus.Trial || t.Status == TenantStatus.PastDue)
            .Select(t => new TenantInfo(t.Id, t.DefaultTimeZone, t.DefaultCulture)).ToListAsync(ct);
        foreach (var t in tenants)
        {
            await using var scope = scopes.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            using var tenantScope = sp.GetRequiredService<ITenantContext>().BeginScope(t.Id);
            using var identity = sp.GetRequiredService<ICurrentUser>().RunAs(SystemUserId, null, "system", t.Culture, isTenantAdmin: true);
            try
            {
                if (requireModule is not null && !await sp.GetRequiredService<Common.Security.IFeatureGate>().IsModuleEnabledAsync(requireModule, ct)) continue;
                await work(sp, t);
                await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Recurring job {Job} failed for tenant {TenantId}", job, t.Id);
            }
        }
    }
}
