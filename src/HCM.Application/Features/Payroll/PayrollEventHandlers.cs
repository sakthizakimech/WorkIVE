using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Domain.Attendance;
using HCM.Domain.Common;
using HCM.Domain.Payroll;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Payroll;

/// <summary>Locking payroll freezes the attendance it was based on; publishing notifies employees.</summary>
internal sealed class PayrollEventHandlers(IReadStore db, INotificationService notifications, IUserDirectory users, IRealtimeNotifier realtime)
    : INotificationHandler<DomainEventNotification<PayrollRunLocked>>,
      INotificationHandler<DomainEventNotification<PayrollRunPublished>>,
      INotificationHandler<DomainEventNotification<PayrollRunCalculated>>
{
    public async Task Handle(DomainEventNotification<PayrollRunLocked> n, CancellationToken ct)
    {
        var e = n.Event;
        var employeeIds = db.Query<Payslip>().Where(p => p.PayrollRunId == e.RunId).Select(p => p.EmployeeId);
        // The read store shares the request's DbContext, so AsTracking() lets the transaction persist the lock.
        var records = await db.Query<AttendanceRecord>().AsTracking()
            .Where(a => employeeIds.Contains(a.EmployeeId) && a.WorkDate >= e.PeriodStart && a.WorkDate <= e.PeriodEnd && !a.IsLocked).ToListAsync(ct);
        foreach (var r in records) r.Lock();
    }

    public async Task Handle(DomainEventNotification<PayrollRunPublished> n, CancellationToken ct)
    {
        var e = n.Event;
        var map = await users.UserIdsByEmployeeAsync(e.EmployeeIds, ct);
        if (map.Count == 0) return;
        var period = new DateTime(e.Year, e.Month, 1).ToString("MMMM yyyy");
        await notifications.NotifyAsync(new NotificationRequest(e.TenantId, map.Values.ToList(), "payroll.payslip.published",
            new Dictionary<string, string> { ["period"] = period }, "/me/payslips"), ct);
    }

    public Task Handle(DomainEventNotification<PayrollRunCalculated> n, CancellationToken ct) =>
        realtime.ToTenantAsync(n.Event.TenantId, "payrollCalculated", new { n.Event.RunId, n.Event.EmployeeCount, n.Event.TotalNet }, ct);
}
