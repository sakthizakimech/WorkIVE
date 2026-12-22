using HCM.Domain.Common;

namespace HCM.Domain.Employees;

public enum AssignmentKind
{
    /// <summary>A second, part-time role in another company of the group alongside the home job.</summary>
    Concurrent = 0,
    /// <summary>A temporary posting to another company; the home company usually keeps paying and recharges the host.</summary>
    Secondment = 1
}

/// <summary>
/// A role in a second company of the group held while the home job continues. The host manager sees the employee in their team, users
/// scoped to the host company or department see them too, the host pays its share of salary when <see cref="PaidByHost"/> is set
/// (scaled by <see cref="Fte"/>), and otherwise the home company can recharge <see cref="RechargePercent"/> of the cost.
/// </summary>
public sealed class SecondaryAssignment : TenantEntity
{
    private SecondaryAssignment() { }

    internal SecondaryAssignment(Guid tenantId, Guid legalEntityId, Guid? departmentId, Guid? positionId, Guid? managerId, string jobTitle,
        AssignmentKind kind, DateOnly start, DateOnly? end, decimal fte, decimal rechargePercent, bool paidByHost, string? notes)
    {
        TenantId = tenantId;
        LegalEntityId = legalEntityId;
        Kind = kind;
        Update(departmentId, positionId, managerId, jobTitle, start, end, fte, rechargePercent, paidByHost, notes);
    }

    public Guid EmployeeId { get; private set; }
    public Guid LegalEntityId { get; private set; }
    public Guid? DepartmentId { get; private set; }
    public Guid? PositionId { get; private set; }
    public Guid? ManagerId { get; private set; }
    public string JobTitle { get; private set; } = default!;
    public AssignmentKind Kind { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    /// <summary>Share of a full-time role spent with the host, 0 &lt; FTE ≤ 1.</summary>
    public decimal Fte { get; private set; }
    /// <summary>Percent of the home company’s cost charged to the host (0–100). Ignored when the host pays directly.</summary>
    public decimal RechargePercent { get; private set; }
    /// <summary>The host company pays its share (FTE) of salary in its own payroll; the home payroll pays the rest.</summary>
    public bool PaidByHost { get; private set; }
    public string? Notes { get; private set; }

    public bool IsActiveOn(DateOnly date) => StartDate <= date && (EndDate is null || EndDate >= date);

    public bool Overlaps(DateOnly from, DateOnly to) => StartDate <= to && (EndDate is null || EndDate >= from);

    internal void Update(Guid? departmentId, Guid? positionId, Guid? managerId, string jobTitle, DateOnly start, DateOnly? end, decimal fte,
        decimal rechargePercent, bool paidByHost, string? notes)
    {
        Rule.Ensure(end is null || end >= start, "invalid_assignment_dates", "The assignment must end on or after its start.");
        Rule.Ensure(fte > 0 && fte <= 1, "invalid_fte", "FTE must be more than 0 and at most 1.");
        Rule.Ensure(rechargePercent is >= 0 and <= 100, "invalid_recharge", "The recharge percent must be between 0 and 100.");
        DepartmentId = departmentId;
        PositionId = positionId;
        ManagerId = managerId;
        JobTitle = Guard.NotEmpty(jobTitle, nameof(jobTitle), 200);
        StartDate = start;
        EndDate = end;
        Fte = Math.Round(fte, 4);
        RechargePercent = paidByHost ? 0 : Math.Round(rechargePercent, 2);
        PaidByHost = paidByHost;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()[..Math.Min(notes.Trim().Length, 500)];
    }

    internal void End(DateOnly end)
    {
        Rule.Ensure(end >= StartDate, "invalid_assignment_dates", "The assignment must end on or after its start.");
        EndDate = end;
    }
}
