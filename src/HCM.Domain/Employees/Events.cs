using HCM.Domain.Common;

namespace HCM.Domain.Employees;

public sealed record EmployeeHired(Guid TenantId, Guid EmployeeId, string EmployeeNumber, DateOnly HireDate, Guid LegalEntityId, Guid? ManagerId) : DomainEvent, IIntegrationEvent;
public sealed record EmployeeProfileUpdated(Guid TenantId, Guid EmployeeId) : DomainEvent;
public sealed record EmployeeAnonymized(Guid TenantId, Guid EmployeeId, DateTime At) : DomainEvent;
public sealed record EmployeeBankAccountChanged(Guid TenantId, Guid EmployeeId) : DomainEvent, IIntegrationEvent;
public sealed record EmployeeTransferred(Guid TenantId, Guid EmployeeId, Guid FromLegalEntityId, Guid ToLegalEntityId, Guid FromDepartmentId, Guid ToDepartmentId, DateOnly EffectiveFrom) : DomainEvent, IIntegrationEvent;
public sealed record EmployeePromoted(Guid TenantId, Guid EmployeeId, Guid? FromGradeId, Guid? ToGradeId, string NewTitle, DateOnly EffectiveFrom) : DomainEvent, IIntegrationEvent;
public sealed record EmployeeSalaryChanged(Guid TenantId, Guid EmployeeId, decimal? OldGross, decimal NewGross, string Currency, DateOnly EffectiveFrom, SalaryChangeReason Reason) : DomainEvent, IIntegrationEvent;
public sealed record EmployeeProbationConfirmed(Guid TenantId, Guid EmployeeId, DateOnly ConfirmedOn) : DomainEvent, IIntegrationEvent;
public sealed record EmployeeSeparationInitiated(Guid TenantId, Guid EmployeeId, TerminationType Type, DateOnly LastWorkingDate) : DomainEvent, IIntegrationEvent;
public sealed record EmployeeTerminated(Guid TenantId, Guid EmployeeId, TerminationType Type, DateOnly LastWorkingDate) : DomainEvent, IIntegrationEvent;
public sealed record EmployeeRehired(Guid TenantId, Guid EmployeeId, DateOnly HireDate) : DomainEvent, IIntegrationEvent;
public sealed record SecondaryAssignmentChanged(Guid TenantId, Guid EmployeeId, Guid LegalEntityId) : DomainEvent;
public sealed record EmployeeOnboardingCompleted(Guid TenantId, Guid EmployeeId) : DomainEvent;
