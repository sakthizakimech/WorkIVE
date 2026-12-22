using System.Text.Json;
using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Organization;
using HCM.Application.Features.Workflow;
using HCM.Domain.Assets;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Employees;

internal sealed class EmployeeWithDetailsSpec : Specification<Employee>
{
    public EmployeeWithDetailsSpec(Guid id) : base(e => e.Id == id)
    {
        Include(nameof(Employee.Dependents)); Include(nameof(Employee.Documents)); Include(nameof(Employee.BankAccounts)); Include(nameof(Employee.Contracts));
        Include(nameof(Employee.JobHistory)); Include(nameof(Employee.Dimensions)); Include($"{nameof(Employee.SalaryHistory)}.{nameof(SalaryRecord.Components)}"); Include(nameof(Employee.Checklist)); Include(nameof(Employee.SecondaryAssignments));
        SplitQuery();
    }
}

public sealed record SalaryLineInput(string ComponentCode, decimal Amount);

// ======================= Hire =======================
[RequirePermission(Permissions.Employees.Create), RequireModule(Modules.Employees)]
public sealed record HireEmployeeCommand(
    string? EmployeeNumber, string FirstName, string? MiddleName, string LastName, string? NativeFullName, string WorkEmail, string? MobilePhone,
    DateOnly? DateOfBirth, Gender Gender, string? Nationality, DateOnly HireDate, EmploymentType EmploymentType, Guid LegalEntityId, Guid? BranchId,
    Guid DepartmentId, Guid? TeamId, Guid? PositionId, Guid? GradeId, Guid? ManagerId, Guid? CostCenterId, string JobTitle, int ProbationMonths,
    ContractType ContractType, DateOnly? ContractEndDate, int NoticePeriodDays, decimal WeeklyHours, string Currency, IReadOnlyList<SalaryLineInput> Salary,
    string? CustomFieldsJson, bool CreateUserAccount = true, Guid? FunctionalManagerId = null, Dictionary<Guid, Guid>? Dimensions = null) : ICommand<HireEmployeeResult>;

public sealed record HireEmployeeResult(Guid EmployeeId, string EmployeeNumber, Guid? UserId, string? TemporaryPassword);

public sealed class HireEmployeeValidator : AbstractValidator<HireEmployeeCommand>
{
    public HireEmployeeValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.WorkEmail).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.JobTitle).NotEmpty().MaximumLength(200);
        RuleFor(x => x.LegalEntityId).NotEmpty();
        RuleFor(x => x.DepartmentId).NotEmpty();
        RuleFor(x => x.ProbationMonths).InclusiveBetween(0, 12);
        RuleFor(x => x.WeeklyHours).InclusiveBetween(1, 84);
        RuleFor(x => x.Currency).NotEmpty().Length(3);
        RuleFor(x => x.Salary).NotEmpty().WithMessage("At least one salary component is required.");
        RuleForEach(x => x.Salary).ChildRules(s => { s.RuleFor(x => x.ComponentCode).NotEmpty(); s.RuleFor(x => x.Amount).GreaterThanOrEqualTo(0); });
        RuleFor(x => x.ContractEndDate).GreaterThan(x => x.HireDate).When(x => x.ContractEndDate is not null);
    }
}

internal sealed class HireEmployeeHandler(
    IRepository<Employee> employees, IReadStore db, ITenantContext tenant, IFeatureGate gate, INumberSequenceService sequences,
    ICustomFieldValidator customFields, ISettingsProvider<EmployeeSettings> settings, IIdentityService identity, IAccessService access) : IRequestHandler<HireEmployeeCommand, HireEmployeeResult>
{
    public async Task<HireEmployeeResult> Handle(HireEmployeeCommand c, CancellationToken ct)
    {
        await gate.EnsureEmployeeCapacityAsync(1, ct);
        var tenantId = tenant.RequireTenantId();
        var le = await db.Query<LegalEntity>().FirstOrDefaultAsync(x => x.Id == c.LegalEntityId, ct) ?? throw new NotFoundException("LegalEntity", c.LegalEntityId);
        if (!await db.Query<Department>().AnyAsync(d => d.Id == c.DepartmentId && d.LegalEntityId == c.LegalEntityId, ct))
            throw new DomainException("Department does not belong to the selected legal entity.", "invalid_department");
        if (c.ManagerId is not null && !await db.Query<Employee>().AnyAsync(e => e.Id == c.ManagerId && e.Status != EmploymentStatus.Terminated, ct))
            throw new DomainException("Manager not found or inactive.", "invalid_manager");
        if (await employees.AnyAsync(e => e.WorkEmail == c.WorkEmail.ToLower(), ct)) throw new ConflictException($"An employee with email {c.WorkEmail} already exists.");
        if (c.GradeId is not null)
        {
            var grade = await db.Query<Grade>().FirstAsync(g => g.Id == c.GradeId, ct);
            var gross = c.Salary.Sum(s => s.Amount);
            if (!grade.IsWithinBand(gross)) throw new DomainException($"Monthly gross {gross:N2} is outside the {grade.Name} salary band.", "outside_band");
        }

        var number = string.IsNullOrWhiteSpace(c.EmployeeNumber) ? await sequences.NextAsync("EMPLOYEE", ct, le.Code) : c.EmployeeNumber.Trim();
        if (await employees.AnyAsync(e => e.EmployeeNumber == number, ct)) throw new ConflictException($"Employee number {number} already exists.");

        if (c.FunctionalManagerId is not null && !await db.Query<Employee>().AnyAsync(e => e.Id == c.FunctionalManagerId && e.Status != EmploymentStatus.Terminated, ct))
            throw new DomainException("Functional manager not found or inactive.", "invalid_manager");
        var dimensions = await DimensionRules.ValidateAsync(db, c.Dimensions, true, ct, c.LegalEntityId);
        var job = new JobDetails(c.LegalEntityId, c.BranchId, c.DepartmentId, c.TeamId, c.PositionId, c.GradeId, c.ManagerId, c.CostCenterId, c.JobTitle,
            c.FunctionalManagerId, dimensions);
        var employee = Employee.Hire(tenantId, number, new PersonName(c.FirstName, c.MiddleName, c.LastName, c.NativeFullName), c.WorkEmail, c.HireDate,
            c.EmploymentType, job, le.CountryCode, c.ProbationMonths, c.Gender, c.DateOfBirth, c.Nationality, c.MobilePhone);
        employee.SetCustomFields(await customFields.ValidateAndNormalizeAsync("Employee", le.CountryCode, c.CustomFieldsJson, ct, le.Id));
        employee.AddContract(await sequences.NextAsync("CONTRACT", ct, le.Code), c.ContractType, c.EmploymentType, c.HireDate, c.ContractEndDate,
            c.NoticePeriodDays, c.ProbationMonths, c.WeeklyHours, null);
        employee.ChangeSalary(c.Currency, c.HireDate, SalaryChangeReason.Hire, c.Salary.Select(s => (s.ComponentCode, s.Amount)));

        var cfg = await settings.GetAsync(new SettingContext(le.CountryCode, le.Id), ct);
        await PositionControl.EnsureVacancyAsync(db, cfg, c.PositionId, null, ct);
        var order = 0;
        foreach (var task in cfg.DefaultOnboardingTasks)
            employee.AddChecklistItem(ChecklistKind.Onboarding, task, "HR", c.HireDate.AddDays(7 + order++), false);

        // HR scoped to some entities, countries or departments may only hire into them.
        await EmployeeScope.EnsureWithinAsync(access, employee, Permissions.Employees.Create, ct);
        await employees.AddAsync(employee, ct);
        // The manager may now have their first report (implicit line-manager access) and reporting trees change.
        if (c.ManagerId is not null || c.FunctionalManagerId is not null) await access.InvalidateAsync(tenantId, null, ct);

        CreatedUser? user = null;
        if (c.CreateUserAccount && cfg.AutoCreateUserOnHire)
        {
            await gate.EnsureUserCapacityAsync(1, ct);
            user = await identity.CreateUserAsync(tenantId, c.WorkEmail, employee.DisplayName, employee.Id, "en", c.MobilePhone, false, null, ct);
            employee.LinkUser(user.UserId);
        }
        return new HireEmployeeResult(employee.Id, number, user?.UserId, user?.TemporaryPassword);
    }
}

// ======================= Personal info =======================
[Authenticated]
public sealed record UpdatePersonalInfoCommand(Guid EmployeeId, string FirstName, string? MiddleName, string LastName, string? NativeFullName, string? PersonalEmail,
    string? MobilePhone, DateOnly? DateOfBirth, Gender Gender, MaritalStatus MaritalStatus, string? Nationality, string? Religion, Address? HomeAddress,
    string? EmergencyContactName, string? EmergencyContactPhone, string? NationalIdNumber, string? TaxIdNumber, string? SocialSecurityNumber, string? CustomFieldsJson) : ICommand<UpdateResult>;

/// <summary>Applied = changed now; PendingApproval = a change request was submitted to the approval workflow.</summary>
public sealed record UpdateResult(bool Applied, Guid? ChangeRequestId);

public sealed class UpdatePersonalInfoValidator : AbstractValidator<UpdatePersonalInfoCommand>
{
    public UpdatePersonalInfoValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PersonalEmail).EmailAddress().When(x => !string.IsNullOrEmpty(x.PersonalEmail));
        RuleFor(x => x.MobilePhone).MaximumLength(30);
    }
}

internal sealed class UpdatePersonalInfoHandler(IRepository<Employee> employees, IRepository<EmployeeChangeRequest> changes, IAccessService access, ICurrentUser user,
    ITenantContext tenant, ISettingsProvider<EmployeeSettings> settings, ICustomFieldValidator customFields, IWorkflowEngine workflow, IClock clock) : IRequestHandler<UpdatePersonalInfoCommand, UpdateResult>
{
    public async Task<UpdateResult> Handle(UpdatePersonalInfoCommand c, CancellationToken ct)
    {
        var isSelf = user.EmployeeId == c.EmployeeId;
        var canEdit = await access.CanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Edit, ct) && await access.HasPermissionAsync(Permissions.Employees.Edit, ct);
        if (!isSelf && !canEdit) throw new ForbiddenException();
        var employee = await employees.GetRequiredAsync(c.EmployeeId, ct);
        var cfg = await settings.GetAsync(new SettingContext(employee.CountryCode, employee.LegalEntityId), ct);

        if (isSelf && !canEdit && cfg.RequireApprovalForProfileChanges)
        {
            var request = EmployeeChangeRequest.Create(tenant.RequireTenantId(), employee.Id, EmployeeChangeType.PersonalInfo,
                JsonSerializer.Serialize(c, SettingsResolver.Json), clock.TodayIn("UTC"), "Profile update");
            await changes.AddAsync(request, ct);
            await workflow.SubmitAsync(request, $"Profile update – {employee.DisplayName}", null, employee.Id, ct);
            return new UpdateResult(false, request.Id);
        }

        await PersonalInfoApplier.ApplyAsync(employee, c, customFields, ct);
        return new UpdateResult(true, null);
    }
}

internal static class PersonalInfoApplier
{
    public static async Task ApplyAsync(Employee employee, UpdatePersonalInfoCommand c, ICustomFieldValidator customFields, CancellationToken ct)
    {
        employee.UpdatePersonalInfo(new PersonName(c.FirstName, c.MiddleName, c.LastName, c.NativeFullName), c.PersonalEmail, c.MobilePhone, c.DateOfBirth, c.Gender,
            c.MaritalStatus, c.Nationality, c.Religion, c.HomeAddress, c.EmergencyContactName, c.EmergencyContactPhone);
        employee.SetIdentifiers(c.NationalIdNumber ?? employee.NationalIdNumber, c.TaxIdNumber ?? employee.TaxIdNumber, c.SocialSecurityNumber ?? employee.SocialSecurityNumber);
        if (c.CustomFieldsJson is not null)
            employee.SetCustomFields(await customFields.ValidateAndNormalizeAsync("Employee", employee.CountryCode, c.CustomFieldsJson, ct, employee.LegalEntityId));
    }
}

[Authenticated]
public sealed record SetEmployeePhotoCommand(Guid EmployeeId, string? PhotoUrl) : ICommand;
internal sealed class SetEmployeePhotoHandler(IRepository<Employee> repo, IAccessService access, ICurrentUser user) : IRequestHandler<SetEmployeePhotoCommand>
{
    public async Task Handle(SetEmployeePhotoCommand c, CancellationToken ct)
    {
        if (user.EmployeeId != c.EmployeeId) await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Edit, ct);
        (await repo.GetRequiredAsync(c.EmployeeId, ct)).SetPhoto(c.PhotoUrl);
    }
}

// ======================= Dependents / documents / bank =======================
[Authenticated]
public sealed record AddDependentCommand(Guid EmployeeId, string Name, DependentRelation Relation, DateOnly? DateOfBirth, Gender Gender, string? Nationality, bool IsInsured) : ICommand<Guid>;
internal sealed class AddDependentHandler(IRepository<Employee> repo, IAccessService access, ICurrentUser user) : IRequestHandler<AddDependentCommand, Guid>
{
    public async Task<Guid> Handle(AddDependentCommand c, CancellationToken ct)
    {
        if (user.EmployeeId != c.EmployeeId) await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Edit, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        return e.AddDependent(c.Name, c.Relation, c.DateOfBirth, c.Gender, c.Nationality, c.IsInsured).Id;
    }
}

[Authenticated]
public sealed record RemoveDependentCommand(Guid EmployeeId, Guid DependentId) : ICommand;
internal sealed class RemoveDependentHandler(IRepository<Employee> repo, IAccessService access, ICurrentUser user) : IRequestHandler<RemoveDependentCommand>
{
    public async Task Handle(RemoveDependentCommand c, CancellationToken ct)
    {
        if (user.EmployeeId != c.EmployeeId) await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Edit, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        e.RemoveDependent(c.DependentId);
    }
}

[RequirePermission(Permissions.Employees.DocumentManage, Permissions.Ess.ProfileEdit)]
public sealed record SaveEmployeeDocumentCommand(Guid EmployeeId, Guid? DocumentId, string DocumentType, string Number, string? IssuingCountry, DateOnly? IssueDate, DateOnly? ExpiryDate, Guid? FileId) : ICommand<Guid>;
public sealed class SaveEmployeeDocumentValidator : AbstractValidator<SaveEmployeeDocumentCommand>
{
    public SaveEmployeeDocumentValidator() { RuleFor(x => x.DocumentType).NotEmpty().MaximumLength(50); RuleFor(x => x.Number).NotEmpty().MaximumLength(100); }
}
internal sealed class SaveEmployeeDocumentHandler(IRepository<Employee> repo, IAccessService access, ICurrentUser user) : IRequestHandler<SaveEmployeeDocumentCommand, Guid>
{
    public async Task<Guid> Handle(SaveEmployeeDocumentCommand c, CancellationToken ct)
    {
        if (user.EmployeeId != c.EmployeeId) await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.DocumentManage, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        if (c.DocumentId is null) return e.AddDocument(c.DocumentType, c.Number, c.IssuingCountry, c.IssueDate, c.ExpiryDate, c.FileId).Id;
        e.RenewDocument(c.DocumentId.Value, c.Number, c.IssueDate, c.ExpiryDate, c.FileId);
        return c.DocumentId.Value;
    }
}

[RequirePermission(Permissions.Employees.DocumentManage)]
public sealed record RemoveEmployeeDocumentCommand(Guid EmployeeId, Guid DocumentId) : ICommand;
internal sealed class RemoveEmployeeDocumentHandler(IRepository<Employee> repo, IAccessService access) : IRequestHandler<RemoveEmployeeDocumentCommand>
{
    public async Task Handle(RemoveEmployeeDocumentCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.DocumentManage, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        e.RemoveDocument(c.DocumentId);
    }
}

[Authenticated]
public sealed record AddBankAccountCommand(Guid EmployeeId, string BankName, string AccountName, string AccountNumber, string? Iban, string? RoutingCode, string? SwiftCode, string Currency, bool MakePrimary) : ICommand<UpdateResult>;
public sealed class AddBankAccountValidator : AbstractValidator<AddBankAccountCommand>
{
    public AddBankAccountValidator()
    {
        RuleFor(x => x.BankName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.AccountName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.AccountNumber).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Iban).Matches("^[A-Z]{2}[0-9]{2}[A-Z0-9]{10,30}$").When(x => !string.IsNullOrEmpty(x.Iban)).WithMessage("Invalid IBAN format.");
        RuleFor(x => x.Currency).NotEmpty().Length(3);
    }
}
internal sealed class AddBankAccountHandler(IRepository<Employee> repo, IRepository<EmployeeChangeRequest> changes, IAccessService access, ICurrentUser user, ITenantContext tenant,
    ISettingsProvider<EmployeeSettings> settings, IWorkflowEngine workflow, IFieldEncryptor encryptor, IClock clock) : IRequestHandler<AddBankAccountCommand, UpdateResult>
{
    public async Task<UpdateResult> Handle(AddBankAccountCommand c, CancellationToken ct)
    {
        var isSelf = user.EmployeeId == c.EmployeeId;
        var canEdit = await access.HasPermissionAsync(Permissions.Employees.BankEdit, ct) && await access.CanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.BankEdit, ct);
        if (!isSelf && !canEdit) throw new ForbiddenException();
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        var cfg = await settings.GetAsync(new SettingContext(e.CountryCode, e.LegalEntityId), ct);
        if (isSelf && !canEdit && cfg.RequireApprovalForBankChanges)
        {
            var payload = c with { AccountNumber = encryptor.Encrypt(c.AccountNumber) };
            var request = EmployeeChangeRequest.Create(tenant.RequireTenantId(), e.Id, EmployeeChangeType.BankAccount, JsonSerializer.Serialize(payload, SettingsResolver.Json), clock.TodayIn("UTC"), "Bank account change");
            await changes.AddAsync(request, ct);
            await workflow.SubmitAsync(request, $"Bank account change – {e.DisplayName}", c.BankName, e.Id, ct);
            return new UpdateResult(false, request.Id);
        }
        e.AddBankAccount(c.BankName, c.AccountName, encryptor.Encrypt(c.AccountNumber), c.Iban, c.RoutingCode, c.SwiftCode, c.Currency, c.MakePrimary);
        return new UpdateResult(true, null);
    }
}

[RequirePermission(Permissions.Employees.BankEdit)]
public sealed record ManageBankAccountCommand(Guid EmployeeId, Guid AccountId, bool Remove) : ICommand;
internal sealed class ManageBankAccountHandler(IRepository<Employee> repo, IAccessService access) : IRequestHandler<ManageBankAccountCommand>
{
    public async Task Handle(ManageBankAccountCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.BankEdit, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        if (c.Remove) e.RemoveBankAccount(c.AccountId); else e.SetPrimaryBankAccount(c.AccountId);
    }
}

// ======================= Contracts / job / salary =======================
[RequirePermission(Permissions.Employees.Edit)]
public sealed record AddContractCommand(Guid EmployeeId, ContractType ContractType, EmploymentType EmploymentType, DateOnly From, DateOnly? To, int NoticePeriodDays, int ProbationMonths, decimal WeeklyHours, Guid? FileId) : ICommand<Guid>;
internal sealed class AddContractHandler(IRepository<Employee> repo, IAccessService access, INumberSequenceService seq) : IRequestHandler<AddContractCommand, Guid>
{
    public async Task<Guid> Handle(AddContractCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Edit, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        return e.AddContract(await seq.NextAsync("CONTRACT", ct), c.ContractType, c.EmploymentType, c.From, c.To, c.NoticePeriodDays, c.ProbationMonths, c.WeeklyHours, c.FileId).Id;
    }
}

public enum JobChangeKind { Transfer, Promotion }

[RequirePermission(Permissions.Employees.Transfer, Permissions.Employees.Promote)]
public sealed record ChangeJobCommand(Guid EmployeeId, JobChangeKind Kind, DateOnly EffectiveFrom, Guid LegalEntityId, Guid? BranchId, Guid DepartmentId, Guid? TeamId,
    Guid? PositionId, Guid? GradeId, Guid? ManagerId, Guid? CostCenterId, string JobTitle, string? Notes, IReadOnlyList<SalaryLineInput>? NewSalary, string? Currency,
    bool RequireApproval = false, Guid? FunctionalManagerId = null, Dictionary<Guid, Guid>? Dimensions = null) : ICommand<UpdateResult>;

internal sealed class ChangeJobHandler(IRepository<Employee> repo, IRepository<EmployeeChangeRequest> changes, IAccessService access, IReadStore db, ITenantContext tenant, IWorkflowEngine workflow, IClock clock, ISettingsProvider<EmployeeSettings> settings) : IRequestHandler<ChangeJobCommand, UpdateResult>
{
    public async Task<UpdateResult> Handle(ChangeJobCommand c, CancellationToken ct)
    {
        var permission = c.Kind == JobChangeKind.Transfer ? Permissions.Employees.Transfer : Permissions.Employees.Promote;
        await access.EnsurePermissionAsync(permission, ct);
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, permission, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        if (c.RequireApproval)
        {
            var type = c.Kind == JobChangeKind.Transfer ? EmployeeChangeType.Transfer : EmployeeChangeType.Promotion;
            var request = EmployeeChangeRequest.Create(tenant.RequireTenantId(), e.Id, type, JsonSerializer.Serialize(c with { RequireApproval = false }, SettingsResolver.Json), c.EffectiveFrom, c.Notes);
            await changes.AddAsync(request, ct);
            await workflow.SubmitAsync(request, $"{c.Kind} – {e.DisplayName}", c.JobTitle, e.Id, ct);
            return new UpdateResult(false, request.Id);
        }
        var applied = await JobChangeApplier.ApplyAsync(e, c, db, clock, settings, ct);
        if (applied) await EmployeeScope.EnsureWithinAsync(access, e, permission, ct);
        // A scheduled change leaves the employee where they are until it is due: check the destination entity now.
        else await access.EnsureLegalEntityAsync(c.LegalEntityId, [permission], ct);
        await access.InvalidateAsync(tenant.RequireTenantId(), null, ct);
        return new UpdateResult(true, null);
    }
}

internal static class EmployeeScope
{
    /// <summary>Throws unless the employee, as changed in memory, is within the user's scope for the permission (hire into, transfer to).</summary>
    public static async Task EnsureWithinAsync(IAccessService access, Employee employee, string permission, CancellationToken ct)
    {
        var filter = await access.EmployeeAccessFilterAsync(permission, ct);
        if (!filter.Compile()(employee))
            throw new ForbiddenException("The legal entity, department or other unit chosen is outside your access.");
    }
}

/// <summary>Position headcount budget: holders versus the position's headcount.</summary>
internal static class PositionControl
{
    public static async Task EnsureVacancyAsync(IReadStore db, EmployeeSettings cfg, Guid? positionId, Guid? employeeId, CancellationToken ct)
    {
        if (!cfg.EnforcePositionHeadcount || positionId is null) return;
        var position = await db.Query<Position>().Where(p => p.Id == positionId).Select(p => new { p.Code, p.Headcount }).FirstOrDefaultAsync(ct)
            ?? throw new DomainException("Position not found.", "invalid_position");
        var holders = await db.Query<Employee>()
            .CountAsync(e => e.PositionId == positionId && e.Id != employeeId && e.Status != EmploymentStatus.Terminated, ct);
        if (holders >= position.Headcount)
            throw new DomainException($"Position {position.Code} is full ({holders} of {position.Headcount}). Raise its headcount or choose a vacant position.", "position_full");
    }
}

internal static class JobChangeApplier
{
    /// <summary>Today in the tenant's time zone: job records dated later are scheduled, not applied.</summary>
    public static async Task<DateOnly> TodayAsync(IReadStore db, IClock clock, CancellationToken ct)
    {
        var tz = await db.Query<HCM.Domain.Tenancy.Tenant>().Select(t => t.DefaultTimeZone).FirstOrDefaultAsync(ct);
        return clock.TodayIn(tz ?? "UTC");
    }

    /// <summary>Records the change; returns false when it is dated in the future and so only scheduled.</summary>
    public static async Task<bool> ApplyAsync(Employee e, ChangeJobCommand c, IReadStore db, IClock clock, ISettingsProvider<EmployeeSettings> settings, CancellationToken ct)
    {
        var today = await TodayAsync(db, clock, ct);
        var le = await db.Query<LegalEntity>().FirstOrDefaultAsync(x => x.Id == c.LegalEntityId, ct) ?? throw new NotFoundException("LegalEntity", c.LegalEntityId);
        if (c.PositionId is not null && c.PositionId != e.PositionId)
            await PositionControl.EnsureVacancyAsync(db, await settings.GetAsync(new SettingContext(le.CountryCode, le.Id), ct), c.PositionId, e.Id, ct);
        if (c.FunctionalManagerId == e.Id) throw new DomainException("An employee cannot be their own functional manager.", "self_manager");
        // Dimensions left out keep their current values.
        // Left out, dimensions carry over; those that do not apply to a new company are dropped (and required ones must then be given).
        var carried = c.Dimensions ?? (c.LegalEntityId != e.LegalEntityId ? e.Dimensions.ToDictionary(d => d.DimensionId, d => d.DimensionValueId) : null);
        var dimensions = carried is null ? null : await DimensionRules.ValidateAsync(db, carried, true, ct, c.LegalEntityId);
        var job = new JobDetails(c.LegalEntityId, c.BranchId, c.DepartmentId, c.TeamId, c.PositionId, c.GradeId, c.ManagerId, c.CostCenterId, c.JobTitle,
            c.FunctionalManagerId, dimensions);
        if (c.Kind == JobChangeKind.Transfer) e.Transfer(job, c.EffectiveFrom, c.Notes, le.CountryCode, today);
        else e.Promote(job, c.EffectiveFrom, c.Notes, today);
        if (c.NewSalary is { Count: > 0 })
            e.ChangeSalary(c.Currency ?? le.BaseCurrency, c.EffectiveFrom, c.Kind == JobChangeKind.Promotion ? SalaryChangeReason.Promotion : SalaryChangeReason.Adjustment,
                c.NewSalary.Select(s => (s.ComponentCode, s.Amount)));
        return c.EffectiveFrom <= today;
    }
}

/// <summary>Corrects an employee's current dimension values without recording a job change (a wrong value entered on hire or transfer).</summary>
[RequirePermission(Permissions.Employees.Edit)]
public sealed record CorrectEmployeeDimensionsCommand(Guid EmployeeId, Dictionary<Guid, Guid>? Dimensions) : ICommand;
internal sealed class CorrectEmployeeDimensionsHandler(IRepository<Employee> repo, IReadStore db, IAccessService access) : IRequestHandler<CorrectEmployeeDimensionsCommand>
{
    public async Task Handle(CorrectEmployeeDimensionsCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Edit, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        var values = await DimensionRules.ValidateAsync(db, c.Dimensions, true, ct, e.LegalEntityId);
        e.CorrectDimensions(values);
        // A dimension scope may now cover the employee, or no longer.
        await EmployeeScope.EnsureWithinAsync(access, e, Permissions.Employees.Edit, ct);
    }
}

/// <summary>Applies job changes whose effective date has arrived (run daily by the scheduler, or on demand by HR).</summary>
[RequirePermission(Permissions.Employees.Transfer, Permissions.Employees.Promote)]
public sealed record ApplyScheduledJobChangesCommand(DateOnly? Today = null) : ICommand<int>;
internal sealed class ApplyScheduledJobChangesHandler(IRepository<Employee> repo, IReadStore db, IClock clock, IAccessService access, ITenantContext tenant)
    : IRequestHandler<ApplyScheduledJobChangesCommand, int>
{
    public async Task<int> Handle(ApplyScheduledJobChangesCommand c, CancellationToken ct)
    {
        var today = c.Today ?? await JobChangeApplier.TodayAsync(db, clock, ct);
        var due = await db.Query<Employee>().Where(e => e.PendingJobFrom != null && e.PendingJobFrom <= today).Select(e => e.Id).ToListAsync(ct);
        if (due.Count == 0) return 0;
        var dimensionOf = await db.Query<DimensionValue>().ToDictionaryAsync(v => v.Id, v => v.DimensionId, ct);
        var countries = await db.Query<LegalEntity>().ToDictionaryAsync(l => l.Id, l => l.CountryCode, ct);
        var applied = 0;
        foreach (var id in due)
        {
            var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(id), ct);
            if (e is null) continue;
            var job = e.CurrentJob(today);
            var country = job is not null && job.LegalEntityId != e.LegalEntityId ? countries.GetValueOrDefault(job.LegalEntityId) : null;
            if (e.ApplyScheduledJob(today, dimensionOf, country)) applied++;
        }
        if (applied > 0) await access.InvalidateAsync(tenant.RequireTenantId(), null, ct);
        return applied;
    }
}

[RequirePermission(Permissions.Employees.SalaryEdit)]
public sealed record ChangeSalaryCommand(Guid EmployeeId, DateOnly EffectiveFrom, SalaryChangeReason Reason, string Currency, IReadOnlyList<SalaryLineInput> Components, string? Notes) : ICommand<Guid>;
public sealed class ChangeSalaryValidator : AbstractValidator<ChangeSalaryCommand>
{
    public ChangeSalaryValidator() { RuleFor(x => x.Components).NotEmpty(); RuleFor(x => x.Currency).Length(3); RuleForEach(x => x.Components).ChildRules(s => s.RuleFor(x => x.Amount).GreaterThanOrEqualTo(0)); }
}
internal sealed class ChangeSalaryHandler(IRepository<Employee> repo, IAccessService access, IReadStore db) : IRequestHandler<ChangeSalaryCommand, Guid>
{
    public async Task<Guid> Handle(ChangeSalaryCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.SalaryEdit, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        var codes = c.Components.Select(x => x.ComponentCode.ToUpperInvariant()).ToList();
        var known = await db.Query<Domain.Payroll.PayComponent>().Where(p => codes.Contains(p.Code)).Select(p => p.Code).ToListAsync(ct);
        var unknown = codes.Except(known).ToList();
        if (unknown.Count > 0) throw new DomainException($"Unknown pay components: {string.Join(", ", unknown)}.", "unknown_component");
        return e.ChangeSalary(c.Currency, c.EffectiveFrom, c.Reason, c.Components.Select(x => (x.ComponentCode, x.Amount)), null, c.Notes).Id;
    }
}

// ======================= Probation / separation =======================
public enum ProbationAction { Confirm, Extend }

[RequirePermission(Permissions.Employees.ConfirmProbation)]
public sealed record ProbationDecisionCommand(Guid EmployeeId, ProbationAction Action, DateOnly Date) : ICommand;
internal sealed class ProbationDecisionHandler(IRepository<Employee> repo, IAccessService access) : IRequestHandler<ProbationDecisionCommand>
{
    public async Task Handle(ProbationDecisionCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.ConfirmProbation, ct);
        var e = await repo.GetRequiredAsync(c.EmployeeId, ct);
        if (c.Action == ProbationAction.Confirm) e.ConfirmProbation(c.Date); else e.ExtendProbation(c.Date);
    }
}

[RequirePermission(Permissions.Employees.Terminate, Permissions.Ess.RequestCreate)]
public sealed record InitiateSeparationCommand(Guid EmployeeId, TerminationType Type, DateOnly NoticeDate, DateOnly LastWorkingDate, string Reason) : ICommand;
public sealed class InitiateSeparationValidator : AbstractValidator<InitiateSeparationCommand>
{
    public InitiateSeparationValidator() { RuleFor(x => x.Reason).NotEmpty().MaximumLength(1000); RuleFor(x => x.LastWorkingDate).GreaterThanOrEqualTo(x => x.NoticeDate); }
}
internal sealed class InitiateSeparationHandler(IRepository<Employee> repo, IAccessService access, ICurrentUser user, ISettingsProvider<EmployeeSettings> settings) : IRequestHandler<InitiateSeparationCommand>
{
    public async Task Handle(InitiateSeparationCommand c, CancellationToken ct)
    {
        var isSelfResignation = user.EmployeeId == c.EmployeeId && c.Type == TerminationType.Resignation;
        if (!isSelfResignation)
        {
            await access.EnsurePermissionAsync(Permissions.Employees.Terminate, ct);
            await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Terminate, ct);
        }
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        e.Separate(c.Type, c.NoticeDate, c.LastWorkingDate, c.Reason);
        var cfg = await settings.GetAsync(new SettingContext(e.CountryCode, e.LegalEntityId), ct);
        foreach (var task in cfg.DefaultOffboardingTasks)
        {
            // Asset return and access revocation must be done before the separation can be completed.
            var blocking = task.Contains("asset", StringComparison.OrdinalIgnoreCase) || task.Contains("access", StringComparison.OrdinalIgnoreCase);
            e.AddChecklistItem(ChecklistKind.Offboarding, task, "HR", c.LastWorkingDate, blocking);
        }
    }
}

[RequirePermission(Permissions.Employees.Terminate)]
public sealed record WithdrawSeparationCommand(Guid EmployeeId) : ICommand;
internal sealed class WithdrawSeparationHandler(IRepository<Employee> repo, IAccessService access, IIdentityService identity, IReadStore db, IClock clock) : IRequestHandler<WithdrawSeparationCommand>
{
    public async Task Handle(WithdrawSeparationCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Terminate, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        var leftAlready = e.LastWorkingDate < await JobChangeApplier.TodayAsync(db, clock, ct);
        e.WithdrawSeparation();
        // Their sign-in was closed after the last day; staying on opens it again.
        if (leftAlready && e.UserId is { } userId) await identity.SetActiveAsync(userId, true, ct);
    }
}

/// <summary>Daily: closes the sign-in of employees whose last working day has passed. Clearance and final settlement carry on without it.</summary>
[RequirePermission(Permissions.Employees.Terminate)]
public sealed record RevokeLeaverAccessCommand(DateOnly? Today = null) : ICommand<int>;
internal sealed class RevokeLeaverAccessHandler(IReadStore db, IIdentityService identity, IUserDirectory users, ISettingsProvider<EmployeeSettings> settings, IClock clock) : IRequestHandler<RevokeLeaverAccessCommand, int>
{
    public async Task<int> Handle(RevokeLeaverAccessCommand c, CancellationToken ct)
    {
        var today = c.Today ?? await JobChangeApplier.TodayAsync(db, clock, ct);
        var leavers = await db.Query<Employee>().Where(e => e.LastWorkingDate != null && e.LastWorkingDate < today && e.UserId != null
            && (e.Status == EmploymentStatus.OnNotice || e.Status == EmploymentStatus.Terminated)).Select(e => new { e.UserId, e.CountryCode, e.LegalEntityId }).ToListAsync(ct);
        var active = (await users.GetManyAsync(leavers.Select(l => l.UserId!.Value), ct)).Where(u => u.IsActive).Select(u => u.UserId).ToHashSet();
        var closed = 0;
        foreach (var l in leavers.Where(l => active.Contains(l.UserId!.Value)))
        {
            if (!(await settings.GetAsync(new SettingContext(l.CountryCode, l.LegalEntityId), ct)).RevokeAccessAfterLastDay) continue;
            await identity.SetActiveAsync(l.UserId!.Value, false, ct);
            closed++;
        }
        return closed;
    }
}

/// <summary>Completes separation. Blocked while category-flagged assets are outstanding (configurable).</summary>
[RequirePermission(Permissions.Employees.Terminate)]
public sealed record CompleteSeparationCommand(Guid EmployeeId) : ICommand;
internal sealed class CompleteSeparationHandler(IRepository<Employee> repo, IAccessService access, IReadStore db, ISettingsProvider<AssetSettings> assetSettings, IIdentityService identity, IClock clock) : IRequestHandler<CompleteSeparationCommand>
{
    public async Task Handle(CompleteSeparationCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Terminate, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        var cfg = await assetSettings.GetAsync(new SettingContext(e.CountryCode, e.LegalEntityId), ct);
        var outstanding = await (from a in db.Query<Asset>()
                                 join cat in db.Query<AssetCategory>() on a.CategoryId equals cat.Id
                                 where a.CurrentEmployeeId == e.Id && a.Status == AssetStatus.Assigned && cat.BlocksFinalSettlement
                                 select a.Id).CountAsync(ct);
        e.CompleteSeparation(clock.TodayIn("UTC"), outstanding, cfg.EnforceClearanceBeforeSettlement);
        if (e.UserId is not null) await identity.SetActiveAsync(e.UserId.Value, false, ct);
    }
}

[Authenticated]
public sealed record CompleteChecklistItemCommand(Guid EmployeeId, Guid ItemId, bool Completed) : ICommand;
internal sealed class CompleteChecklistItemHandler(IRepository<Employee> repo, IAccessService access, ICurrentUser user, IClock clock) : IRequestHandler<CompleteChecklistItemCommand>
{
    public async Task Handle(CompleteChecklistItemCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Edit, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        if (c.Completed) e.CompleteChecklistItem(c.ItemId, user.UserName ?? "system", clock.UtcNow); else e.ReopenChecklistItem(c.ItemId);
    }
}

[RequirePermission(Permissions.Employees.Edit)]
public sealed record AddChecklistItemCommand(Guid EmployeeId, ChecklistKind Kind, string Title, string? OwnerRole, DateOnly? DueDate, bool IsBlocking) : ICommand<Guid>;
internal sealed class AddChecklistItemHandler(IRepository<Employee> repo, IAccessService access) : IRequestHandler<AddChecklistItemCommand, Guid>
{
    public async Task<Guid> Handle(AddChecklistItemCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Edit, ct);
        var e = await repo.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        return e.AddChecklistItem(c.Kind, c.Title, c.OwnerRole, c.DueDate, c.IsBlocking).Id;
    }
}

[RequirePermission(Permissions.Employees.Delete)]
public sealed record DeleteEmployeeCommand(Guid EmployeeId) : ICommand;
internal sealed class DeleteEmployeeHandler(IRepository<Employee> repo, IAccessService access, IReadStore db) : IRequestHandler<DeleteEmployeeCommand>
{
    public async Task Handle(DeleteEmployeeCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Delete, ct);
        if (await db.Query<Domain.Payroll.Payslip>().AnyAsync(p => p.EmployeeId == c.EmployeeId, ct))
            throw new ConflictException("Employees with payroll history cannot be deleted. Terminate them instead.");
        repo.Remove(await repo.GetRequiredAsync(c.EmployeeId, ct));
    }
}
