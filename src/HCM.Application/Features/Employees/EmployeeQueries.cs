using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Employees;

public sealed record EmployeeFilter(Guid? LegalEntityId = null, Guid? DepartmentId = null, Guid? BranchId = null, EmploymentStatus? Status = null,
    bool IncludeTerminated = false, Guid? ManagerId = null, string? CountryCode = null, Guid? RegionId = null, Guid? DimensionValueId = null);

[RequirePermission(Permissions.Employees.View, Permissions.Ess.ProfileView), RequireModule(Modules.Employees)]
public sealed record ListEmployeesQuery(PageRequest Page, EmployeeFilter Filter) : IQuery<PagedResult<EmployeeListItemDto>>;

/// <summary>Mobile infinite-scroll variant with cursor pagination.</summary>
[RequirePermission(Permissions.Employees.View, Permissions.Ess.ProfileView)]
public sealed record ListEmployeesCursorQuery(string? Search, EmployeeFilter Filter, string? Cursor, int Take = 20) : IQuery<CursorPage<EmployeeListItemDto>>;

internal static class EmployeeQueryExtensions
{
    public static IQueryable<Employee> ApplyFilter(this IQueryable<Employee> q, EmployeeFilter f, string? search)
    {
        if (!f.IncludeTerminated && f.Status is null) q = q.Where(e => e.Status != EmploymentStatus.Terminated);
        if (f.Status is not null) q = q.Where(e => e.Status == f.Status);
        // A company, department or manager filter also lists people assigned there from another company of the group today.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (f.LegalEntityId is not null) q = q.Where(e => e.LegalEntityId == f.LegalEntityId
            || e.SecondaryAssignments.Any(a => a.LegalEntityId == f.LegalEntityId && a.StartDate <= today && (a.EndDate == null || a.EndDate >= today)));
        if (f.DepartmentId is not null) q = q.Where(e => e.DepartmentId == f.DepartmentId
            || e.SecondaryAssignments.Any(a => a.DepartmentId == f.DepartmentId && a.StartDate <= today && (a.EndDate == null || a.EndDate >= today)));
        if (f.BranchId is not null) q = q.Where(e => e.BranchId == f.BranchId);
        if (f.ManagerId is not null) q = q.Where(e => e.ManagerId == f.ManagerId
            || e.SecondaryAssignments.Any(a => a.ManagerId == f.ManagerId && a.StartDate <= today && (a.EndDate == null || a.EndDate >= today)));
        if (!string.IsNullOrWhiteSpace(f.CountryCode)) q = q.Where(e => e.CountryCode == f.CountryCode);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(e => e.DisplayName.Contains(s) || e.EmployeeNumber.Contains(s) || e.WorkEmail.Contains(s) || e.JobTitle.Contains(s));
        }
        return q;
    }

    /// <summary>Region (with its sub-regions) and dimension value (with the values below it), resolved the same way as access scopes.</summary>
    public static async Task<IQueryable<Employee>> ApplyOrgFiltersAsync(this IQueryable<Employee> q, EmployeeFilter f, IScopeResolver scopes, CancellationToken ct)
    {
        if (f.RegionId is { } region && (await scopes.ResolveAsync(DataScope.Region, region.ToString(), null, ct)).Filter() is { } byRegion) q = q.Where(byRegion);
        else if (f.RegionId is not null) q = q.Where(_ => false);
        if (f.DimensionValueId is { } value && (await scopes.ResolveAsync(DataScope.Dimension, value.ToString(), null, ct)).Filter() is { } byValue) q = q.Where(byValue);
        else if (f.DimensionValueId is not null) q = q.Where(_ => false);
        return q;
    }

    public static IQueryable<EmployeeListItemDto> ToListItem(this IQueryable<Employee> q, IReadStore db) =>
        q.Select(e => new EmployeeListItemDto(e.Id, e.EmployeeNumber, e.DisplayName, e.JobTitle, e.WorkEmail, e.MobilePhone, e.PhotoUrl, e.Status, e.HireDate,
            e.LegalEntityId, db.Query<LegalEntity>().Where(x => x.Id == e.LegalEntityId).Select(x => x.Name).FirstOrDefault(),
            e.DepartmentId, db.Query<Department>().Where(x => x.Id == e.DepartmentId).Select(x => x.Name).FirstOrDefault(),
            e.BranchId, db.Query<Branch>().Where(x => x.Id == e.BranchId).Select(x => x.Name).FirstOrDefault(),
            e.ManagerId, db.Query<Employee>().Where(x => x.Id == e.ManagerId).Select(x => x.DisplayName).FirstOrDefault(),
            e.CountryCode, e.UserId));
}

internal sealed class ListEmployeesHandler(IReadStore db, IAccessService access, IScopeResolver scopes) : IRequestHandler<ListEmployeesQuery, PagedResult<EmployeeListItemDto>>
{
    public async Task<PagedResult<EmployeeListItemDto>> Handle(ListEmployeesQuery q, CancellationToken ct)
    {
        var scope = await access.EmployeeFilterAsync(Permissions.Employees.View, ct);
        var query = await db.Query<Employee>().Where(scope).ApplyFilter(q.Filter, q.Page.Search).ApplyOrgFiltersAsync(q.Filter, scopes, ct);
        var total = await query.CountAsync(ct);
        query = q.Page.Sort switch
        {
            "number" => query.OrderBy(e => e.EmployeeNumber),
            "-number" => query.OrderByDescending(e => e.EmployeeNumber),
            "hireDate" => query.OrderBy(e => e.HireDate),
            "-hireDate" => query.OrderByDescending(e => e.HireDate),
            "-name" => query.OrderByDescending(e => e.DisplayName),
            "jobTitle" => query.OrderBy(e => e.JobTitle),
            "-jobTitle" => query.OrderByDescending(e => e.JobTitle),
            _ => query.OrderBy(e => e.DisplayName)
        };
        var items = await query.Skip(q.Page.Skip).Take(q.Page.SafePageSize).ToListItem(db).ToListAsync(ct);
        return new PagedResult<EmployeeListItemDto>(items, total, q.Page.SafePage, q.Page.SafePageSize);
    }
}

internal sealed class ListEmployeesCursorHandler(IReadStore db, IAccessService access, IScopeResolver scopes) : IRequestHandler<ListEmployeesCursorQuery, CursorPage<EmployeeListItemDto>>
{
    public async Task<CursorPage<EmployeeListItemDto>> Handle(ListEmployeesCursorQuery q, CancellationToken ct)
    {
        var take = Math.Clamp(q.Take, 1, 100);
        var scope = await access.EmployeeFilterAsync(Permissions.Employees.View, ct);
        var query = await db.Query<Employee>().Where(scope).ApplyFilter(q.Filter, q.Search).ApplyOrgFiltersAsync(q.Filter, scopes, ct);
        if (Cursor.Decode(q.Cursor) is { } c) query = query.Where(e => e.CreatedAt < c.SortKey || (e.CreatedAt == c.SortKey && e.Id.CompareTo(c.Id) < 0));
        var rows = await query.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id).Take(take + 1).Select(e => new { e.Id, e.CreatedAt }).ToListAsync(ct);
        var ids = rows.Take(take).Select(r => r.Id).ToList();
        var items = await db.Query<Employee>().Where(e => ids.Contains(e.Id)).ToListItem(db).ToListAsync(ct);
        var ordered = ids.Select(id => items.First(i => i.Id == id)).ToList();
        var last = rows.Take(take).LastOrDefault();
        return new CursorPage<EmployeeListItemDto>(ordered, rows.Count > take && last is not null ? Cursor.Encode(last.CreatedAt, last.Id) : null, rows.Count > take);
    }
}

/// <summary>Lightweight search for pickers (managers, handover, approvers).</summary>
[Authenticated]
public sealed record SearchEmployeesQuery(string? Search, Guid? LegalEntityId, int Take = 20) : IQuery<IReadOnlyList<EmployeeLiteDto>>;
internal sealed class SearchEmployeesHandler(IReadStore db) : IRequestHandler<SearchEmployeesQuery, IReadOnlyList<EmployeeLiteDto>>
{
    public async Task<IReadOnlyList<EmployeeLiteDto>> Handle(SearchEmployeesQuery q, CancellationToken ct) =>
        await db.Query<Employee>().ApplyFilter(new EmployeeFilter(q.LegalEntityId), q.Search).OrderBy(e => e.DisplayName).Take(Math.Clamp(q.Take, 1, 50))
            .Select(e => new EmployeeLiteDto(e.Id, e.EmployeeNumber, e.DisplayName, e.JobTitle, e.PhotoUrl, e.DepartmentId, e.UserId)).ToListAsync(ct);
}

[Authenticated]
public sealed record GetEmployeeQuery(Guid Id) : IQuery<EmployeeDetailDto>;

internal sealed class GetEmployeeHandler(IReadStore db, IAccessService access, IClock clock, IFieldEncryptor encryptor) : IRequestHandler<GetEmployeeQuery, EmployeeDetailDto>
{
    public async Task<EmployeeDetailDto> Handle(GetEmployeeQuery q, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(q.Id, Permissions.Employees.View, ct);
        var e = await db.Query<Employee>()
            .Include(x => x.Dependents).Include(x => x.Documents).Include(x => x.BankAccounts).Include(x => x.Contracts)
            .Include(x => x.JobHistory).Include(x => x.SalaryHistory).ThenInclude(s => s.Components).Include(x => x.Checklist).Include(x => x.Dimensions)
            .FirstOrDefaultAsync(x => x.Id == q.Id, ct) ?? throw new NotFoundException("Employee", q.Id);

        var canSalary = await access.CanViewFieldAsync(MaskedFields.Salary, e.Id, ct);
        var canBank = await access.CanViewFieldAsync(MaskedFields.Bank, e.Id, ct);
        var canIds = await access.CanViewFieldAsync(MaskedFields.NationalId, e.Id, ct) || await access.HasPermissionAsync(Permissions.Employees.Edit, ct);
        var today = clock.TodayIn("UTC");

        var leIds = e.JobHistory.Select(j => j.LegalEntityId).Append(e.LegalEntityId).Distinct().ToList();
        var deptIds = e.JobHistory.Select(j => j.DepartmentId).Append(e.DepartmentId).Distinct().ToList();
        var gradeIds = e.JobHistory.Where(j => j.GradeId != null).Select(j => j.GradeId!.Value).Distinct().ToList();
        var mgrIds = e.JobHistory.Where(j => j.ManagerId != null).Select(j => j.ManagerId!.Value)
            .Concat(e.FunctionalManagerId is { } fm ? [fm] : []).Distinct().ToList();
        var les = await db.Query<LegalEntity>().Where(x => leIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var depts = await db.Query<Department>().Where(x => deptIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var grades = await db.Query<Grade>().Where(x => gradeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var mgrs = await db.Query<Employee>().Where(x => mgrIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
        var branch = e.BranchId is null ? null : await db.Query<Branch>().Where(b => b.Id == e.BranchId).Select(b => b.Name).FirstOrDefaultAsync(ct);
        var componentNames = await db.Query<PayComponent>().ToDictionaryAsync(c => c.Code, c => c.Name.Resolve("en"), ct);

        string MaskBank(string number)
        {
            var plain = SafeDecrypt(number);
            return canBank ? plain : MaskedFields.Mask(plain);
        }

        return new EmployeeDetailDto(e.Id, e.EmployeeNumber, e.Name, e.DisplayName, e.WorkEmail, e.PersonalEmail, e.MobilePhone, e.DateOfBirth, e.Gender, e.MaritalStatus,
            e.Nationality, e.Religion, e.HomeAddress, e.EmergencyContactName, e.EmergencyContactPhone, e.PhotoUrl, e.Status, e.EmploymentType, e.HireDate, e.ProbationEndDate,
            e.ConfirmationDate, e.NoticeDate, e.LastWorkingDate, e.TerminationType, e.TerminationReason,
            canIds ? e.NationalIdNumber : MaskedFields.Mask(e.NationalIdNumber), canIds ? e.TaxIdNumber : MaskedFields.Mask(e.TaxIdNumber),
            canIds ? e.SocialSecurityNumber : MaskedFields.Mask(e.SocialSecurityNumber),
            e.LegalEntityId, les.GetValueOrDefault(e.LegalEntityId), e.BranchId, branch, e.DepartmentId, depts.GetValueOrDefault(e.DepartmentId), e.TeamId, e.PositionId,
            e.GradeId, e.GradeId is null ? null : grades.GetValueOrDefault(e.GradeId.Value), e.ManagerId, e.ManagerId is null ? null : mgrs.GetValueOrDefault(e.ManagerId.Value),
            e.CostCenterId, e.JobTitle, e.CountryCode, e.UserId, e.CustomFieldsJson, Math.Round(e.YearsOfService(today), 2), !canSalary, !canBank,
            e.Dependents.Select(d => new DependentDto(d.Id, d.Name, d.Relation, d.DateOfBirth, d.Gender, d.Nationality, d.IsInsured)).ToList(),
            e.Documents.OrderBy(d => d.ExpiryDate).Select(d => new DocumentDto(d.Id, d.DocumentType, canIds ? d.Number : MaskedFields.Mask(d.Number), d.IssuingCountry, d.IssueDate, d.ExpiryDate, d.FileId,
                d.IsExpired(today), d.ExpiryDate is null ? null : d.ExpiryDate.Value.DayNumber - today.DayNumber)).ToList(),
            e.BankAccounts.Select(b => new BankAccountDto(b.Id, b.BankName, b.AccountName, MaskBank(b.AccountNumber), canBank ? b.Iban : MaskedFields.Mask(b.Iban), b.RoutingCode, b.SwiftCode, b.Currency, b.IsPrimary)).ToList(),
            e.Contracts.OrderByDescending(c => c.EffectiveFrom).Select(c => new ContractDto(c.Id, c.ContractNumber, c.ContractType, c.EmploymentType, c.EffectiveFrom, c.EffectiveTo, c.NoticePeriodDays, c.ProbationMonths, c.WeeklyHours, c.DocumentFileId)).ToList(),
            e.JobHistory.OrderByDescending(j => j.EffectiveFrom).Select(j => new JobHistoryDto(j.Id, j.EffectiveFrom, j.EffectiveTo, j.Reason, j.JobTitle, j.LegalEntityId, les.GetValueOrDefault(j.LegalEntityId),
                j.DepartmentId, depts.GetValueOrDefault(j.DepartmentId), j.GradeId, j.GradeId is null ? null : grades.GetValueOrDefault(j.GradeId.Value), j.ManagerId,
                j.ManagerId is null ? null : mgrs.GetValueOrDefault(j.ManagerId.Value), j.Notes)).ToList(),
            canSalary
                ? e.SalaryHistory.OrderByDescending(s => s.EffectiveFrom).Select(s => new SalaryHistoryDto(s.Id, s.EffectiveFrom, s.EffectiveTo, s.Reason, s.Currency, s.MonthlyGross,
                    s.Components.Select(c => new SalaryComponentDto(c.ComponentCode, componentNames.GetValueOrDefault(c.ComponentCode), c.Amount)).ToList(), s.Notes)).ToList()
                : [],
            e.Checklist.OrderBy(c => c.Kind).ThenBy(c => c.Order).Select(c => new ChecklistItemDto(c.Id, c.Kind, c.Title, c.OwnerRole, c.DueDate, c.IsBlocking, c.IsCompleted, c.CompletedAt, c.CompletedBy)).ToList(),
            e.FunctionalManagerId, e.FunctionalManagerId is null ? null : mgrs.GetValueOrDefault(e.FunctionalManagerId.Value),
            e.Dimensions.ToDictionary(d => d.DimensionId, d => d.DimensionValueId));
    }

    private string SafeDecrypt(string value)
    {
        try { return encryptor.Decrypt(value); } catch (FormatException) { return value; } catch (System.Security.Cryptography.CryptographicException) { return value; }
    }
}

[RequirePermission(Permissions.Employees.View), RequireModule(Modules.Employees)]
public sealed record GetExpiringDocumentsQuery(int WithinDays = 60, bool IncludeExpired = true) : IQuery<IReadOnlyList<ExpiringDocumentDto>>;
internal sealed class GetExpiringDocumentsHandler(IReadStore db, IAccessService access, IClock clock) : IRequestHandler<GetExpiringDocumentsQuery, IReadOnlyList<ExpiringDocumentDto>>
{
    public async Task<IReadOnlyList<ExpiringDocumentDto>> Handle(GetExpiringDocumentsQuery q, CancellationToken ct)
    {
        var today = clock.TodayIn("UTC");
        var until = today.AddDays(Math.Clamp(q.WithinDays, 1, 730));
        var ids = await access.ScopedEmployeeIdsAsync(Permissions.Employees.View, ct);
        var rows = await (from d in db.Query<EmployeeDocument>()
                          join e in db.Query<Employee>() on d.EmployeeId equals e.Id
                          where ids.Contains(e.Id) && e.Status != EmploymentStatus.Terminated && d.ExpiryDate != null && d.ExpiryDate <= until && (q.IncludeExpired || d.ExpiryDate >= today)
                          orderby d.ExpiryDate
                          select new { e.Id, e.EmployeeNumber, e.DisplayName, DocId = d.Id, d.DocumentType, d.Number, d.ExpiryDate }).Take(1000).ToListAsync(ct);
        return rows.Select(r => new ExpiringDocumentDto(r.Id, r.EmployeeNumber, r.DisplayName, r.DocId, r.DocumentType, MaskedFields.Mask(r.Number), r.ExpiryDate!.Value, r.ExpiryDate!.Value.DayNumber - today.DayNumber)).ToList();
    }
}

/// <summary>Estimated end-of-service benefit (gratuity) plus leave encashment for an employee as of a date.</summary>
[RequirePermission(Permissions.Payroll.SettlementManage, Permissions.Employees.SalaryView)]
public sealed record EstimateEndOfServiceQuery(Guid EmployeeId, DateOnly AsOf, TerminationType TerminationType) : IQuery<EndOfServiceEstimateDto>;
