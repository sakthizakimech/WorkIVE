using HCM.Domain.Common;
using HCM.Domain.Employees;

namespace HCM.Domain.Tests;

public class SecondaryAssignmentTests
{
    private static readonly Guid Home = Guid.NewGuid();
    private static readonly Guid Host = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();

    private static Employee NewEmployee() => Employee.Hire(Guid.NewGuid(), "E-1", new PersonName("Sam", null, "Lee", null), "sam@example.com", new DateOnly(2024, 1, 1),
        EmploymentType.FullTime, new JobDetails(Home, null, Guid.NewGuid(), null, null, null, null, null, "Analyst"), "AE", 0);

    [Fact]
    public void Overlapping_assignments_may_not_exceed_one_fte()
    {
        var e = NewEmployee();
        e.AddSecondaryAssignment(Host, null, null, null, "Support", AssignmentKind.Concurrent, new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 30), 0.6m, 0, true, null);
        // Overlaps from March: 0.6 + 0.5 > 1.
        Assert.ThrowsAny<DomainException>(() =>
            e.AddSecondaryAssignment(Other, null, null, null, "Projects", AssignmentKind.Concurrent, new DateOnly(2026, 3, 1), null, 0.5m, 0, false, null));
        // After the first one ends there is room again.
        e.AddSecondaryAssignment(Other, null, null, null, "Projects", AssignmentKind.Concurrent, new DateOnly(2026, 7, 1), null, 0.5m, 0, false, null);
        Assert.Equal(0.6m, e.HostPaidFte(new DateOnly(2026, 2, 1)));
        Assert.Equal(0m, e.HostPaidFte(new DateOnly(2026, 8, 1)));
    }

    [Fact]
    public void An_assignment_must_be_in_another_company_with_valid_values()
    {
        var e = NewEmployee();
        Assert.ThrowsAny<DomainException>(() => e.AddSecondaryAssignment(Home, null, null, null, "x", AssignmentKind.Concurrent, new DateOnly(2026, 1, 1), null, 0.2m, 0, false, null));
        Assert.ThrowsAny<DomainException>(() => e.AddSecondaryAssignment(Host, null, null, null, "x", AssignmentKind.Concurrent, new DateOnly(2026, 1, 1), null, 0m, 0, false, null));
        Assert.ThrowsAny<DomainException>(() => e.AddSecondaryAssignment(Host, null, null, null, "x", AssignmentKind.Concurrent, new DateOnly(2026, 1, 1), new DateOnly(2025, 1, 1), 0.2m, 0, false, null));
        Assert.ThrowsAny<DomainException>(() => e.AddSecondaryAssignment(Host, null, null, e.Id, "x", AssignmentKind.Concurrent, new DateOnly(2026, 1, 1), null, 0.2m, 0, false, null));
        // A host-paid assignment carries no recharge.
        var a = e.AddSecondaryAssignment(Host, null, null, null, "x", AssignmentKind.Secondment, new DateOnly(2026, 1, 1), null, 1m, 40m, true, null);
        Assert.Equal(0m, a.RechargePercent);
        e.EndSecondaryAssignment(a.Id, new DateOnly(2026, 3, 31));
        Assert.False(a.IsActiveOn(new DateOnly(2026, 4, 1)));
    }
}
