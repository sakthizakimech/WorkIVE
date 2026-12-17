using HCM.Domain.Common;
using HCM.Domain.Employees;

namespace HCM.Application.Features.Employees;

public sealed record EmployeeListItemDto(Guid Id, string EmployeeNumber, string DisplayName, string JobTitle, string WorkEmail, string? MobilePhone, string? PhotoUrl,
    EmploymentStatus Status, DateOnly HireDate, Guid LegalEntityId, string? LegalEntityName, Guid DepartmentId, string? DepartmentName, Guid? BranchId, string? BranchName,
    Guid? ManagerId, string? ManagerName, string CountryCode, Guid? UserId);

public sealed record EmployeeLiteDto(Guid Id, string EmployeeNumber, string DisplayName, string JobTitle, string? PhotoUrl, Guid DepartmentId, Guid? UserId);

public sealed record DependentDto(Guid Id, string Name, DependentRelation Relation, DateOnly? DateOfBirth, Gender Gender, string? Nationality, bool IsInsured);
public sealed record DocumentDto(Guid Id, string DocumentType, string Number, string? IssuingCountry, DateOnly? IssueDate, DateOnly? ExpiryDate, Guid? FileId, bool IsExpired, int? DaysToExpiry);
public sealed record BankAccountDto(Guid Id, string BankName, string AccountName, string AccountNumber, string? Iban, string? RoutingCode, string? SwiftCode, string Currency, bool IsPrimary);
public sealed record ContractDto(Guid Id, string ContractNumber, ContractType ContractType, EmploymentType EmploymentType, DateOnly EffectiveFrom, DateOnly? EffectiveTo, int NoticePeriodDays, int ProbationMonths, decimal WeeklyHours, Guid? DocumentFileId);
public sealed record JobHistoryDto(Guid Id, DateOnly EffectiveFrom, DateOnly? EffectiveTo, JobChangeReason Reason, string JobTitle, Guid LegalEntityId, string? LegalEntityName,
    Guid DepartmentId, string? DepartmentName, Guid? GradeId, string? GradeName, Guid? ManagerId, string? ManagerName, string? Notes);
public sealed record SalaryComponentDto(string Code, string? Name, decimal Amount);
public sealed record SalaryHistoryDto(Guid Id, DateOnly EffectiveFrom, DateOnly? EffectiveTo, SalaryChangeReason Reason, string Currency, decimal MonthlyGross, IReadOnlyList<SalaryComponentDto> Components, string? Notes);
public sealed record ChecklistItemDto(Guid Id, ChecklistKind Kind, string Title, string? OwnerRole, DateOnly? DueDate, bool IsBlocking, bool IsCompleted, DateTime? CompletedAt, string? CompletedBy);

public sealed record EmployeeDetailDto(
    Guid Id, string EmployeeNumber, PersonName Name, string DisplayName, string WorkEmail, string? PersonalEmail, string? MobilePhone, DateOnly? DateOfBirth, Gender Gender,
    MaritalStatus MaritalStatus, string? Nationality, string? Religion, Address? HomeAddress, string? EmergencyContactName, string? EmergencyContactPhone, string? PhotoUrl,
    EmploymentStatus Status, EmploymentType EmploymentType, DateOnly HireDate, DateOnly? ProbationEndDate, DateOnly? ConfirmationDate, DateOnly? NoticeDate,
    DateOnly? LastWorkingDate, TerminationType? TerminationType, string? TerminationReason, string? NationalIdNumber, string? TaxIdNumber, string? SocialSecurityNumber,
    Guid LegalEntityId, string? LegalEntityName, Guid? BranchId, string? BranchName, Guid DepartmentId, string? DepartmentName, Guid? TeamId, Guid? PositionId, Guid? GradeId, string? GradeName,
    Guid? ManagerId, string? ManagerName, Guid? CostCenterId, string JobTitle, string CountryCode, Guid? UserId, string CustomFieldsJson, decimal YearsOfService,
    bool SalaryMasked, bool BankMasked,
    IReadOnlyList<DependentDto> Dependents, IReadOnlyList<DocumentDto> Documents, IReadOnlyList<BankAccountDto> BankAccounts, IReadOnlyList<ContractDto> Contracts,
    IReadOnlyList<JobHistoryDto> JobHistory, IReadOnlyList<SalaryHistoryDto> SalaryHistory, IReadOnlyList<ChecklistItemDto> Checklist,
    Guid? FunctionalManagerId = null, string? FunctionalManagerName = null, IReadOnlyDictionary<Guid, Guid>? Dimensions = null);

public sealed record ExpiringDocumentDto(Guid EmployeeId, string EmployeeNumber, string EmployeeName, Guid DocumentId, string DocumentType, string Number, DateOnly ExpiryDate, int DaysToExpiry);

public sealed record EndOfServiceEstimateDto(decimal Amount, string Currency, decimal ServiceYears, string Breakdown, decimal LeaveEncashmentDays, decimal LeaveEncashmentAmount, decimal Total);
