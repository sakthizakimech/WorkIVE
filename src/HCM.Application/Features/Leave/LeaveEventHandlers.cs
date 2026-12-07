using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Leave;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Leave;

/// <summary>On approval: debit the ledger and notify. On cancellation of approved leave: reverse the debit.</summary>
internal sealed class LeaveLedgerHandlers(IRepository<LeaveLedgerEntry> ledger, IReadStore db, IClock clock, INotificationService notifications, IUserDirectory users)
    : INotificationHandler<DomainEventNotification<LeaveRequestApproved>>,
      INotificationHandler<DomainEventNotification<LeaveRequestCancelled>>,
      INotificationHandler<DomainEventNotification<LeaveRequestRejected>>
{
    public async Task Handle(DomainEventNotification<LeaveRequestApproved> n, CancellationToken ct)
    {
        var e = n.Event;
        var type = await db.Query<LeaveType>().FirstAsync(t => t.Id == e.LeaveTypeId, ct);
        if (type.IsBalanceTracked)
            await ledger.AddAsync(LeaveLedgerEntry.Create(e.TenantId, e.EmployeeId, e.LeaveTypeId, e.StartDate.Year, e.StartDate, LeaveLedgerEntryType.Taken, -e.Days, e.LeaveRequestId,
                $"Leave {e.StartDate:yyyy-MM-dd} to {e.EndDate:yyyy-MM-dd}"), ct);
        await NotifyEmployeeAsync(e.TenantId, e.EmployeeId, "leave.approved", new() { ["leaveType"] = type.Name.Resolve("en"), ["start"] = e.StartDate.ToString("dd MMM yyyy"), ["end"] = e.EndDate.ToString("dd MMM yyyy"), ["days"] = e.Days.ToString("0.#") }, $"/leave/requests/{e.LeaveRequestId}", ct);
    }

    public async Task Handle(DomainEventNotification<LeaveRequestCancelled> n, CancellationToken ct)
    {
        var e = n.Event;
        if (!e.WasApproved) return;
        var taken = await db.Query<LeaveLedgerEntry>().Where(l => l.ReferenceId == e.LeaveRequestId && l.EntryType == LeaveLedgerEntryType.Taken).FirstOrDefaultAsync(ct);
        if (taken is null) return;
        await ledger.AddAsync(LeaveLedgerEntry.Create(e.TenantId, e.EmployeeId, e.LeaveTypeId, taken.Year, clock.TodayIn("UTC"), LeaveLedgerEntryType.Reversal, -taken.Amount, e.LeaveRequestId, "Cancelled leave reversal"), ct);
    }

    public Task Handle(DomainEventNotification<LeaveRequestRejected> n, CancellationToken ct) =>
        NotifyEmployeeAsync(n.Event.TenantId, n.Event.EmployeeId, "leave.rejected", new(), $"/leave/requests/{n.Event.LeaveRequestId}", ct);

    private async Task NotifyEmployeeAsync(Guid tenantId, Guid employeeId, string eventCode, Dictionary<string, string> data, string link, CancellationToken ct)
    {
        var user = await users.FindByEmployeeAsync(employeeId, ct);
        if (user is null) return;
        data["employeeName"] = user.DisplayName;
        await notifications.NotifyAsync(new NotificationRequest(tenantId, [user.UserId], eventCode, data, link), ct);
    }
}
