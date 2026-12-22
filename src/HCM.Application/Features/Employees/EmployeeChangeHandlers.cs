using System.Text.Json;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Organization;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using MediatR;
using Microsoft.Extensions.Logging;

namespace HCM.Application.Features.Employees;

/// <summary>Applies an employee change request once its workflow is approved (same transaction as the approval).</summary>
internal sealed class ApplyEmployeeChangeHandler(
    IRepository<EmployeeChangeRequest> changes, IRepository<Employee> employees, IReadStore db, ICustomFieldValidator customFields, IClock clock, ISettingsProvider<EmployeeSettings> settings,
    INotificationService notifications, IUserDirectory users, ILogger<ApplyEmployeeChangeHandler> logger)
    : INotificationHandler<DomainEventNotification<EmployeeChangeApproved>>
{
    public async Task Handle(DomainEventNotification<EmployeeChangeApproved> n, CancellationToken ct)
    {
        var request = await changes.GetRequiredAsync(n.Event.RequestId, ct);
        if (request.AppliedAt is not null) return;
        var employee = await employees.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(request.EmployeeId), ct) ?? throw new NotFoundException("Employee", request.EmployeeId);
        switch (request.ChangeType)
        {
            case EmployeeChangeType.PersonalInfo:
                await PersonalInfoApplier.ApplyAsync(employee, Read<UpdatePersonalInfoCommand>(request), customFields, ct);
                break;
            case EmployeeChangeType.BankAccount:
                var bank = Read<AddBankAccountCommand>(request);
                // Account number was encrypted when the request was created.
                employee.AddBankAccount(bank.BankName, bank.AccountName, bank.AccountNumber, bank.Iban, bank.RoutingCode, bank.SwiftCode, bank.Currency, bank.MakePrimary);
                break;
            case EmployeeChangeType.Transfer:
            case EmployeeChangeType.Promotion:
                await JobChangeApplier.ApplyAsync(employee, Read<ChangeJobCommand>(request), db, clock, settings, ct);
                break;
            case EmployeeChangeType.SalaryChange:
                var salary = Read<ChangeSalaryCommand>(request);
                employee.ChangeSalary(salary.Currency, salary.EffectiveFrom, salary.Reason, salary.Components.Select(x => (x.ComponentCode, x.Amount)), null, salary.Notes);
                break;
            default:
                logger.LogWarning("No applier for change type {ChangeType} (request {RequestId})", request.ChangeType, request.Id);
                return;
        }
        request.MarkApplied(clock.UtcNow);

        var user = await users.FindByEmployeeAsync(employee.Id, ct);
        if (user is not null)
            await notifications.NotifyAsync(new NotificationRequest(n.Event.TenantId, [user.UserId], "employee.change.applied",
                new Dictionary<string, string> { ["employeeName"] = employee.DisplayName, ["changeType"] = request.ChangeType.ToString() }, "/me/profile"), ct);
    }

    private static T Read<T>(EmployeeChangeRequest r) =>
        JsonSerializer.Deserialize<T>(r.PayloadJson, SettingsResolver.Json) ?? throw new DomainException("Change request payload is invalid.", "invalid_payload");
}
