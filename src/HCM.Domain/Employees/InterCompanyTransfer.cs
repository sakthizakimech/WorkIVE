using HCM.Domain.Common;

namespace HCM.Domain.Employees;

/// <summary>
/// A move to another company of the group. With continuous service the gratuity clock keeps running and the new company takes over the
/// liability; with settle-and-restart the old company pays the award (and, if chosen, unused leave) in its own payroll and service for
/// gratuity starts again on <see cref="EffectiveDate"/>. Payroll splits the transfer month between the two companies by date.
/// </summary>
public sealed class InterCompanyTransfer : TenantEntity, IAggregateRoot
{
    private InterCompanyTransfer() { }

    public Guid EmployeeId { get; private set; }
    public Guid FromLegalEntityId { get; private set; }
    public Guid ToLegalEntityId { get; private set; }
    /// <summary>First day with the new company.</summary>
    public DateOnly EffectiveDate { get; private set; }
    public TransferServiceMode Mode { get; private set; }
    public TransferLeaveHandling LeaveHandling { get; private set; }
    public string PreviousEmployeeNumber { get; private set; } = default!;
    public string NewEmployeeNumber { get; private set; } = default!;
    public decimal SettledGratuity { get; private set; }
    public decimal EncashedLeaveDays { get; private set; }
    public decimal EncashedLeaveAmount { get; private set; }
    public decimal ForfeitedLeaveDays { get; private set; }
    public string? Notes { get; private set; }

    public static InterCompanyTransfer Create(Guid tenantId, Guid employeeId, Guid from, Guid to, DateOnly effectiveDate, TransferServiceMode mode,
        TransferLeaveHandling leave, string previousNumber, string newNumber, string? notes)
    {
        Rule.Ensure(from != to, "same_company", "The employee is already in this company.");
        return new InterCompanyTransfer
        {
            TenantId = tenantId, EmployeeId = employeeId, FromLegalEntityId = from, ToLegalEntityId = to, EffectiveDate = effectiveDate, Mode = mode,
            LeaveHandling = leave, PreviousEmployeeNumber = previousNumber, NewEmployeeNumber = newNumber, Notes = notes?.Trim()
        };
    }

    public void RecordSettlement(decimal gratuity, decimal encashedDays, decimal encashedAmount, decimal forfeitedDays)
    {
        SettledGratuity = gratuity;
        EncashedLeaveDays = encashedDays;
        EncashedLeaveAmount = encashedAmount;
        ForfeitedLeaveDays = forfeitedDays;
    }
}
