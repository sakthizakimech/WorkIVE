using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Organization;

// ======================= DTOs =======================
public sealed record LegalEntityDto(Guid Id, string Code, string Name, string CountryCode, string BaseCurrency, string? RegistrationNumber, string? TaxNumber,
    Address? Address, string TimeZone, string? EmployerBankId, string? PayerBankRoutingCode, string? PayerIban, bool IsActive, Guid? ParentId = null);
public sealed record BranchDto(Guid Id, Guid LegalEntityId, string Code, string Name, Address? Address, string TimeZone, Geofence? Geofence, Guid? HolidayCalendarId, bool IsActive);
public sealed record DepartmentDto(Guid Id, Guid LegalEntityId, Guid? BranchId, Guid? ParentId, string Code, string Name, Guid? HeadEmployeeId, string? HeadEmployeeName, Guid? CostCenterId, bool IsActive, int EmployeeCount);
public sealed record TeamDto(Guid Id, Guid DepartmentId, string Name, Guid? LeadEmployeeId, bool IsActive);
public sealed record CostCenterDto(Guid Id, string Code, string Name, Guid? LegalEntityId, string? GlAccount, bool IsActive);
public sealed record GradeDto(Guid Id, string Code, string Name, int Level, decimal? MinSalary, decimal? MaxSalary, string? Currency, bool IsActive);
public sealed record PositionDto(Guid Id, string Code, LocalizedText Title, Guid DepartmentId, Guid? GradeId, Guid? ReportsToPositionId, int Headcount, int Filled, bool IsActive)
{
    /// <summary>Budgeted seats not yet filled.</summary>
    public int Vacant => Math.Max(0, Headcount - Filled);
}
public sealed record CountryDto(Guid Id, string Code, LocalizedText Name, string CurrencyCode, string DefaultCulture, string DefaultTimeZone, string DateFormat, string PhoneCode,
    List<DayOfWeek> WeekendDays, List<string> IdDocumentTypes, List<string> AddressFormat, string? PayrollRuleCode, string StatutoryRulesJson, bool IsActive);
public sealed record CustomFieldDto(Guid Id, string EntityType, string Key, LocalizedText Label, CustomFieldType FieldType, string? Section, bool IsRequired, bool IsSensitive,
    int Order, string? LookupTypeCode, List<CustomFieldOption> Options, string? ValidationRegex, List<string> CountryCodes, bool IsActive,
    List<Guid> LegalEntityIds, List<Guid> RegionIds);
public sealed record OrgChartNode(Guid EmployeeId, string Name, string JobTitle, string? PhotoUrl, Guid? ManagerId, string? DepartmentName, int DirectReports);

// ======================= Legal entities =======================
[RequirePermission(Permissions.Organization.View)]
/// <summary>A company offered in the top-bar switcher.</summary>
public sealed record MyCompanyDto(Guid Id, string Code, string Name, string CountryCode, Guid? ParentId, int Depth);

/// <summary>
/// Companies the user can work in: those their groups cover as a whole, plus those of the employees they may see.
/// Listed parent first, children indented under it.
/// </summary>
[Authenticated]
public sealed record ListMyCompaniesQuery : IQuery<IReadOnlyList<MyCompanyDto>>;
internal sealed class ListMyCompaniesHandler(IReadStore db, IAccessService access) : IRequestHandler<ListMyCompaniesQuery, IReadOnlyList<MyCompanyDto>>
{
    public async Task<IReadOnlyList<MyCompanyDto>> Handle(ListMyCompaniesQuery q, CancellationToken ct)
    {
        var all = await db.Query<LegalEntity>().Where(l => l.IsActive).Select(l => new { l.Id, l.Code, l.Name, l.CountryCode, l.ParentId }).ToListAsync(ct);
        var access2 = await access.GetAsync(ct);
        HashSet<Guid> mine;
        if (access2.IsTenantAdmin || access2.Grants.Values.SelectMany(g => g).Any(g => g.LegalEntities is null)) mine = all.Select(l => l.Id).ToHashSet();
        else
        {
            mine = access2.Grants.Values.SelectMany(g => g).SelectMany(g => g.LegalEntities ?? []).ToHashSet();
            var filter = await access.EmployeeAccessFilterAsync(Permissions.Employees.View, ct);
            mine.UnionWith(await db.Query<Employee>().Where(filter).Select(e => e.LegalEntityId).Distinct().ToListAsync(ct));
        }
        var visible = all.Where(l => mine.Contains(l.Id)).ToList();
        var ids = visible.Select(l => l.Id).ToHashSet();
        var result = new List<MyCompanyDto>();
        void Add(Guid? parent, int depth)
        {
            // Roots are companies whose parent the user cannot pick (or that have none).
            foreach (var l in visible.Where(l => parent is null ? l.ParentId is null || !ids.Contains(l.ParentId.Value) : l.ParentId == parent).OrderBy(l => l.Name))
            {
                if (result.Any(r => r.Id == l.Id)) continue;
                result.Add(new MyCompanyDto(l.Id, l.Code, l.Name, l.CountryCode, l.ParentId, depth));
                Add(l.Id, depth + 1);
            }
        }
        Add(null, 0);
        return result;
    }
}

public sealed record ListLegalEntitiesQuery : IQuery<IReadOnlyList<LegalEntityDto>>;
internal sealed class ListLegalEntitiesHandler(IReadStore db) : IRequestHandler<ListLegalEntitiesQuery, IReadOnlyList<LegalEntityDto>>
{
    public async Task<IReadOnlyList<LegalEntityDto>> Handle(ListLegalEntitiesQuery q, CancellationToken ct) =>
        await db.Query<LegalEntity>().OrderBy(x => x.Name).Select(x => new LegalEntityDto(x.Id, x.Code, x.Name, x.CountryCode, x.BaseCurrency, x.RegistrationNumber,
            x.TaxNumber, x.Address, x.TimeZone, x.EmployerBankId, x.PayerBankRoutingCode, x.PayerIban, x.IsActive, x.ParentId)).ToListAsync(ct);
}

[RequirePermission(Permissions.Organization.Manage)]
public sealed record SaveLegalEntityCommand(Guid? Id, string Code, string Name, string CountryCode, string BaseCurrency, string TimeZone, string? RegistrationNumber,
    string? TaxNumber, Address? Address, string? EmployerBankId, string? PayerBankRoutingCode, string? PayerIban, bool IsActive = true, Guid? ParentId = null) : ICommand<Guid>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => Id;
}

public sealed class SaveLegalEntityValidator : AbstractValidator<SaveLegalEntityCommand>
{
    public SaveLegalEntityValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.CountryCode).NotEmpty().Length(2);
        RuleFor(x => x.BaseCurrency).NotEmpty().Length(3);
        RuleFor(x => x.TimeZone).NotEmpty();
    }
}

internal sealed class SaveLegalEntityHandler(IRepository<LegalEntity> repo, IReadStore db, ITenantContext tenant, ITenantProvisioner provisioner) : IRequestHandler<SaveLegalEntityCommand, Guid>
{
    public async Task<Guid> Handle(SaveLegalEntityCommand c, CancellationToken ct)
    {
        if (!await db.Query<Country>().AnyAsync(x => x.Code == c.CountryCode.ToUpper(), ct)) throw new DomainException($"Country {c.CountryCode} is not configured.");
        LegalEntity e;
        if (c.Id is null)
        {
            if (await repo.AnyAsync(x => x.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Legal entity code '{c.Code}' already exists.");
            var newCountry = !await repo.AnyAsync(x => x.CountryCode == c.CountryCode.ToUpper(), ct);
            e = LegalEntity.Create(tenant.RequireTenantId(), c.Code, c.Name, c.CountryCode, c.BaseCurrency, c.TimeZone, c.RegistrationNumber, c.TaxNumber, c.Address);
            await repo.AddAsync(e, ct);
            // First entity in a country: bring in that country's statutory leave, holidays and pay components.
            if (newCountry) await provisioner.AddCountryAsync(e.TenantId, e.CountryCode, ct);
        }
        else
        {
            e = await repo.GetRequiredAsync(c.Id.Value, ct);
            e.Update(c.Name, c.RegistrationNumber, c.TaxNumber, c.Address, c.TimeZone, c.IsActive);
        }
        e.SetBankDetails(c.EmployerBankId, c.PayerBankRoutingCode, c.PayerIban);
        if (c.ParentId is not null)
        {
            if (!await db.Query<LegalEntity>().AnyAsync(x => x.Id == c.ParentId, ct)) throw new NotFoundException("LegalEntity", c.ParentId);
            var parents = await db.Query<LegalEntity>().ToDictionaryAsync(x => x.Id, x => x.ParentId, ct);
            Hierarchy.EnsureNoCycle(e.Id, c.ParentId, parents);
        }
        e.SetParent(c.ParentId);
        return e.Id;
    }
}

// ======================= Branches =======================
[RequirePermission(Permissions.Organization.View)]
public sealed record ListBranchesQuery(Guid? LegalEntityId) : IQuery<IReadOnlyList<BranchDto>>;
internal sealed class ListBranchesHandler(IReadStore db) : IRequestHandler<ListBranchesQuery, IReadOnlyList<BranchDto>>
{
    public async Task<IReadOnlyList<BranchDto>> Handle(ListBranchesQuery q, CancellationToken ct) =>
        await db.Query<Branch>().Where(x => q.LegalEntityId == null || x.LegalEntityId == q.LegalEntityId).OrderBy(x => x.Name)
            .Select(x => new BranchDto(x.Id, x.LegalEntityId, x.Code, x.Name, x.Address, x.TimeZone, x.Geofence, x.HolidayCalendarId, x.IsActive)).ToListAsync(ct);
}

[RequirePermission(Permissions.Organization.Manage)]
public sealed record SaveBranchCommand(Guid? Id, Guid LegalEntityId, string Code, string Name, string TimeZone, Address? Address, Geofence? Geofence, Guid? HolidayCalendarId, bool IsActive = true) : ICommand<Guid>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}
public sealed class SaveBranchValidator : AbstractValidator<SaveBranchCommand>
{
    public SaveBranchValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.LegalEntityId).NotEmpty();
        RuleFor(x => x.Geofence!.RadiusMeters).InclusiveBetween(20, 50000).When(x => x.Geofence is not null);
        RuleFor(x => x.Geofence!.Latitude).InclusiveBetween(-90, 90).When(x => x.Geofence is not null);
        RuleFor(x => x.Geofence!.Longitude).InclusiveBetween(-180, 180).When(x => x.Geofence is not null);
    }
}
internal sealed class SaveBranchHandler(IRepository<Branch> repo, ITenantContext tenant) : IRequestHandler<SaveBranchCommand, Guid>
{
    public async Task<Guid> Handle(SaveBranchCommand c, CancellationToken ct)
    {
        if (c.Id is null)
        {
            if (await repo.AnyAsync(x => x.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Branch code '{c.Code}' already exists.");
            var b = Branch.Create(tenant.RequireTenantId(), c.LegalEntityId, c.Code, c.Name, c.TimeZone, c.Address, c.Geofence, c.HolidayCalendarId);
            await repo.AddAsync(b, ct);
            return b.Id;
        }
        var e = await repo.GetRequiredAsync(c.Id.Value, ct);
        e.Update(c.Name, c.TimeZone, c.Address, c.Geofence, c.HolidayCalendarId, c.IsActive);
        return e.Id;
    }
}

// ======================= Departments =======================
[RequirePermission(Permissions.Organization.View)]
public sealed record ListDepartmentsQuery(Guid? LegalEntityId) : IQuery<IReadOnlyList<DepartmentDto>>;
internal sealed class ListDepartmentsHandler(IReadStore db) : IRequestHandler<ListDepartmentsQuery, IReadOnlyList<DepartmentDto>>
{
    public async Task<IReadOnlyList<DepartmentDto>> Handle(ListDepartmentsQuery q, CancellationToken ct) =>
        await db.Query<Department>().Where(x => q.LegalEntityId == null || x.LegalEntityId == q.LegalEntityId).OrderBy(x => x.Name)
            .Select(x => new DepartmentDto(x.Id, x.LegalEntityId, x.BranchId, x.ParentId, x.Code, x.Name, x.HeadEmployeeId,
                db.Query<Employee>().Where(e => e.Id == x.HeadEmployeeId).Select(e => e.DisplayName).FirstOrDefault(),
                x.CostCenterId, x.IsActive,
                db.Query<Employee>().Count(e => e.DepartmentId == x.Id && e.Status != EmploymentStatus.Terminated))).ToListAsync(ct);
}

[RequirePermission(Permissions.Organization.Manage)]
public sealed record SaveDepartmentCommand(Guid? Id, Guid LegalEntityId, string Code, string Name, Guid? ParentId, Guid? BranchId, Guid? CostCenterId, Guid? HeadEmployeeId, bool IsActive = true) : ICommand<Guid>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}
public sealed class SaveDepartmentValidator : AbstractValidator<SaveDepartmentCommand>
{
    public SaveDepartmentValidator() { RuleFor(x => x.Code).NotEmpty().MaximumLength(30); RuleFor(x => x.Name).NotEmpty().MaximumLength(200); RuleFor(x => x.LegalEntityId).NotEmpty(); }
}
internal sealed class SaveDepartmentHandler(IRepository<Department> repo, IReadStore db, ITenantContext tenant) : IRequestHandler<SaveDepartmentCommand, Guid>
{
    public async Task<Guid> Handle(SaveDepartmentCommand c, CancellationToken ct)
    {
        if (c.Id is null)
        {
            if (await repo.AnyAsync(x => x.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Department code '{c.Code}' already exists.");
            var d = Department.Create(tenant.RequireTenantId(), c.LegalEntityId, c.Code, c.Name, c.ParentId, c.BranchId, c.CostCenterId);
            d.AssignHead(c.HeadEmployeeId);
            await repo.AddAsync(d, ct);
            return d.Id;
        }
        await EnsureNoCycleAsync(c.Id.Value, c.ParentId, ct);
        var e = await repo.GetRequiredAsync(c.Id.Value, ct);
        e.Update(c.Name, c.ParentId, c.BranchId, c.CostCenterId, c.HeadEmployeeId, c.IsActive);
        return e.Id;
    }

    private async Task EnsureNoCycleAsync(Guid id, Guid? parentId, CancellationToken ct)
    {
        var parents = await db.Query<Department>().Select(d => new { d.Id, d.ParentId }).ToDictionaryAsync(d => d.Id, d => d.ParentId, ct);
        var current = parentId;
        var guard = 0;
        while (current is not null && guard++ < 100)
        {
            if (current == id) throw new DomainException("Department hierarchy cannot contain cycles.", "hierarchy_cycle");
            current = parents.GetValueOrDefault(current.Value);
        }
    }
}

// ======================= Teams / cost centers / grades / positions =======================
[RequirePermission(Permissions.Organization.View)]
public sealed record ListTeamsQuery(Guid? DepartmentId) : IQuery<IReadOnlyList<TeamDto>>;
internal sealed class ListTeamsHandler(IReadStore db) : IRequestHandler<ListTeamsQuery, IReadOnlyList<TeamDto>>
{
    public async Task<IReadOnlyList<TeamDto>> Handle(ListTeamsQuery q, CancellationToken ct) =>
        await db.Query<Team>().Where(x => q.DepartmentId == null || x.DepartmentId == q.DepartmentId).OrderBy(x => x.Name)
            .Select(x => new TeamDto(x.Id, x.DepartmentId, x.Name, x.LeadEmployeeId, x.IsActive)).ToListAsync(ct);
}

[RequirePermission(Permissions.Organization.Manage)]
public sealed record SaveTeamCommand(Guid? Id, Guid DepartmentId, string Name, Guid? LeadEmployeeId, bool IsActive = true) : ICommand<Guid>, IDepartmentRequest
{
    Guid IDepartmentRequest.TargetDepartmentId => DepartmentId;
}
internal sealed class SaveTeamHandler(IRepository<Team> repo, ITenantContext tenant) : IRequestHandler<SaveTeamCommand, Guid>
{
    public async Task<Guid> Handle(SaveTeamCommand c, CancellationToken ct)
    {
        if (c.Id is null) { var t = Team.Create(tenant.RequireTenantId(), c.DepartmentId, c.Name, c.LeadEmployeeId); await repo.AddAsync(t, ct); return t.Id; }
        var e = await repo.GetRequiredAsync(c.Id.Value, ct);
        e.Update(c.Name, c.LeadEmployeeId, c.IsActive);
        return e.Id;
    }
}

[RequirePermission(Permissions.Organization.View)]
public sealed record ListCostCentersQuery : IQuery<IReadOnlyList<CostCenterDto>>;
internal sealed class ListCostCentersHandler(IReadStore db) : IRequestHandler<ListCostCentersQuery, IReadOnlyList<CostCenterDto>>
{
    public async Task<IReadOnlyList<CostCenterDto>> Handle(ListCostCentersQuery q, CancellationToken ct) =>
        await db.Query<CostCenter>().OrderBy(x => x.Code).Select(x => new CostCenterDto(x.Id, x.Code, x.Name, x.LegalEntityId, x.GlAccount, x.IsActive)).ToListAsync(ct);
}

[RequirePermission(Permissions.Organization.Manage)]
public sealed record SaveCostCenterCommand(Guid? Id, string Code, string Name, Guid? LegalEntityId, string? GlAccount, bool IsActive = true) : ICommand<Guid>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}
internal sealed class SaveCostCenterHandler(IRepository<CostCenter> repo, ITenantContext tenant) : IRequestHandler<SaveCostCenterCommand, Guid>
{
    public async Task<Guid> Handle(SaveCostCenterCommand c, CancellationToken ct)
    {
        if (c.Id is null)
        {
            if (await repo.AnyAsync(x => x.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Cost center '{c.Code}' already exists.");
            var cc = CostCenter.Create(tenant.RequireTenantId(), c.Code, c.Name, c.LegalEntityId, c.GlAccount); await repo.AddAsync(cc, ct); return cc.Id;
        }
        var e = await repo.GetRequiredAsync(c.Id.Value, ct);
        e.Update(c.Name, c.GlAccount, c.IsActive);
        return e.Id;
    }
}

[RequirePermission(Permissions.Organization.View)]
public sealed record ListGradesQuery : IQuery<IReadOnlyList<GradeDto>>;
internal sealed class ListGradesHandler(IReadStore db) : IRequestHandler<ListGradesQuery, IReadOnlyList<GradeDto>>
{
    public async Task<IReadOnlyList<GradeDto>> Handle(ListGradesQuery q, CancellationToken ct) =>
        await db.Query<Grade>().OrderBy(x => x.Level).Select(x => new GradeDto(x.Id, x.Code, x.Name, x.Level, x.MinSalary, x.MaxSalary, x.Currency, x.IsActive)).ToListAsync(ct);
}

[RequirePermission(Permissions.Organization.Manage), TenantWide]
public sealed record SaveGradeCommand(Guid? Id, string Code, string Name, int Level, decimal? MinSalary, decimal? MaxSalary, string? Currency, bool IsActive = true) : ICommand<Guid>;
internal sealed class SaveGradeHandler(IRepository<Grade> repo, ITenantContext tenant) : IRequestHandler<SaveGradeCommand, Guid>
{
    public async Task<Guid> Handle(SaveGradeCommand c, CancellationToken ct)
    {
        if (c.Id is null)
        {
            if (await repo.AnyAsync(x => x.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Grade '{c.Code}' already exists.");
            var g = Grade.Create(tenant.RequireTenantId(), c.Code, c.Name, c.Level, c.MinSalary, c.MaxSalary, c.Currency); await repo.AddAsync(g, ct); return g.Id;
        }
        var e = await repo.GetRequiredAsync(c.Id.Value, ct);
        e.Update(c.Name, c.Level, c.MinSalary, c.MaxSalary, c.Currency, c.IsActive);
        return e.Id;
    }
}

[RequirePermission(Permissions.Organization.View)]
/// <param name="VacantOnly">Only active positions with budgeted headcount left (the vacancy list).</param>
public sealed record ListPositionsQuery(Guid? DepartmentId, bool VacantOnly = false) : IQuery<IReadOnlyList<PositionDto>>;
internal sealed class ListPositionsHandler(IReadStore db) : IRequestHandler<ListPositionsQuery, IReadOnlyList<PositionDto>>
{
    public async Task<IReadOnlyList<PositionDto>> Handle(ListPositionsQuery q, CancellationToken ct)
    {
        var list = await db.Query<Position>().Where(x => q.DepartmentId == null || x.DepartmentId == q.DepartmentId).OrderBy(x => x.Code)
            .Select(x => new PositionDto(x.Id, x.Code, x.Title, x.DepartmentId, x.GradeId, x.ReportsToPositionId, x.Headcount,
                db.Query<Employee>().Count(e => e.PositionId == x.Id && e.Status != EmploymentStatus.Terminated), x.IsActive)).ToListAsync(ct);
        return q.VacantOnly ? list.Where(p => p.IsActive && p.Vacant > 0).ToList() : list;
    }
}

[RequirePermission(Permissions.Organization.Manage)]
public sealed record SavePositionCommand(Guid? Id, string Code, LocalizedText Title, Guid DepartmentId, Guid? GradeId, Guid? ReportsToPositionId, int Headcount, bool IsActive = true) : ICommand<Guid>, IDepartmentRequest
{
    Guid IDepartmentRequest.TargetDepartmentId => DepartmentId;
}
internal sealed class SavePositionHandler(IRepository<Position> repo, ITenantContext tenant) : IRequestHandler<SavePositionCommand, Guid>
{
    public async Task<Guid> Handle(SavePositionCommand c, CancellationToken ct)
    {
        if (c.Id is null)
        {
            if (await repo.AnyAsync(x => x.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Position '{c.Code}' already exists.");
            var p = Position.Create(tenant.RequireTenantId(), c.Code, c.Title, c.DepartmentId, c.GradeId, c.ReportsToPositionId, c.Headcount); await repo.AddAsync(p, ct); return p.Id;
        }
        var e = await repo.GetRequiredAsync(c.Id.Value, ct);
        e.Update(c.Title, c.DepartmentId, c.GradeId, c.ReportsToPositionId, c.Headcount, c.IsActive);
        return e.Id;
    }
}

// ======================= Generic delete for org units =======================
public enum OrgUnitType { LegalEntity, Branch, Department, Team, CostCenter, Grade, Position }

[RequirePermission(Permissions.Organization.Manage)]
public sealed record DeleteOrgUnitCommand(OrgUnitType Type, Guid Id) : ICommand;
internal sealed class DeleteOrgUnitHandler(IRepository<LegalEntity> le, IRepository<Branch> br, IRepository<Department> dep, IRepository<Team> team,
    IRepository<CostCenter> cc, IRepository<Grade> grade, IRepository<Position> pos, IReadStore db, IAccessService access) : IRequestHandler<DeleteOrgUnitCommand>
{
    public async Task Handle(DeleteOrgUnitCommand c, CancellationToken ct)
    {
        // The unit's legal entity must be within the user's reach; grades (and cost centres without an entity) are company-wide.
        Guid? entity = c.Type switch
        {
            OrgUnitType.LegalEntity => c.Id,
            OrgUnitType.Branch => await db.Query<Branch>().Where(x => x.Id == c.Id).Select(x => (Guid?)x.LegalEntityId).FirstOrDefaultAsync(ct),
            OrgUnitType.Department => await db.Query<Department>().Where(x => x.Id == c.Id).Select(x => (Guid?)x.LegalEntityId).FirstOrDefaultAsync(ct),
            OrgUnitType.Team => await (from t in db.Query<Team>() join d in db.Query<Department>() on t.DepartmentId equals d.Id where t.Id == c.Id select (Guid?)d.LegalEntityId).FirstOrDefaultAsync(ct),
            OrgUnitType.Position => await (from p in db.Query<Position>() join d in db.Query<Department>() on p.DepartmentId equals d.Id where p.Id == c.Id select (Guid?)d.LegalEntityId).FirstOrDefaultAsync(ct),
            OrgUnitType.CostCenter => await db.Query<CostCenter>().Where(x => x.Id == c.Id).Select(x => x.LegalEntityId).FirstOrDefaultAsync(ct),
            _ => null
        };
        await access.EnsureLegalEntityAsync(entity, [Permissions.Organization.Manage], ct);
        var inUse = c.Type switch
        {
            OrgUnitType.LegalEntity => await db.Query<Employee>().AnyAsync(e => e.LegalEntityId == c.Id, ct),
            OrgUnitType.Branch => await db.Query<Employee>().AnyAsync(e => e.BranchId == c.Id, ct),
            OrgUnitType.Department => await db.Query<Employee>().AnyAsync(e => e.DepartmentId == c.Id, ct) || await db.Query<Department>().AnyAsync(d => d.ParentId == c.Id, ct),
            OrgUnitType.Team => await db.Query<Employee>().AnyAsync(e => e.TeamId == c.Id, ct),
            OrgUnitType.CostCenter => await db.Query<Employee>().AnyAsync(e => e.CostCenterId == c.Id, ct),
            OrgUnitType.Grade => await db.Query<Employee>().AnyAsync(e => e.GradeId == c.Id, ct),
            OrgUnitType.Position => await db.Query<Employee>().AnyAsync(e => e.PositionId == c.Id, ct),
            _ => false
        };
        if (inUse) throw new ConflictException("This item is in use and cannot be deleted. Deactivate it instead.");
        switch (c.Type)
        {
            case OrgUnitType.LegalEntity: le.Remove(await le.GetRequiredAsync(c.Id, ct)); break;
            case OrgUnitType.Branch: br.Remove(await br.GetRequiredAsync(c.Id, ct)); break;
            case OrgUnitType.Department: dep.Remove(await dep.GetRequiredAsync(c.Id, ct)); break;
            case OrgUnitType.Team: team.Remove(await team.GetRequiredAsync(c.Id, ct)); break;
            case OrgUnitType.CostCenter: cc.Remove(await cc.GetRequiredAsync(c.Id, ct)); break;
            case OrgUnitType.Grade: grade.Remove(await grade.GetRequiredAsync(c.Id, ct)); break;
            case OrgUnitType.Position: pos.Remove(await pos.GetRequiredAsync(c.Id, ct)); break;
        }
    }
}

// ======================= Org chart =======================
[Authenticated]
public sealed record GetOrgChartQuery(Guid? RootEmployeeId, int Depth = 3) : IQuery<IReadOnlyList<OrgChartNode>>;
internal sealed class GetOrgChartHandler(IReadStore db) : IRequestHandler<GetOrgChartQuery, IReadOnlyList<OrgChartNode>>
{
    private sealed record Row(Guid Id, string DisplayName, string JobTitle, string? PhotoUrl, Guid? ManagerId, string? Dept);

    public async Task<IReadOnlyList<OrgChartNode>> Handle(GetOrgChartQuery q, CancellationToken ct)
    {
        var all = await db.Query<Employee>().Where(e => e.Status != EmploymentStatus.Terminated)
            .Select(e => new Row(e.Id, e.DisplayName, e.JobTitle, e.PhotoUrl, e.ManagerId, db.Query<Department>().Where(d => d.Id == e.DepartmentId).Select(d => d.Name).FirstOrDefault()))
            .ToListAsync(ct);
        var ids = all.Select(e => e.Id).ToHashSet();
        var children = all.ToLookup(e => e.ManagerId);
        var roots = q.RootEmployeeId is null ? all.Where(e => e.ManagerId is null || !ids.Contains(e.ManagerId.Value)).ToList() : all.Where(e => e.Id == q.RootEmployeeId).ToList();
        var maxDepth = Math.Clamp(q.Depth, 1, 10);
        var result = new List<OrgChartNode>();
        var stack = new Stack<(Row Node, int Depth)>(roots.Select(r => (r, 1)));
        while (stack.Count > 0)
        {
            var (n, depth) = stack.Pop();
            result.Add(new OrgChartNode(n.Id, n.DisplayName, n.JobTitle, n.PhotoUrl, n.ManagerId, n.Dept, children[n.Id].Count()));
            if (depth < maxDepth) foreach (var child in children[n.Id]) stack.Push((child, depth + 1));
        }
        return result;
    }
}

// ======================= Countries (global reference) =======================
[Authenticated, AllowWithoutTenant]
public sealed record ListCountriesQuery(bool ActiveOnly = true) : IQuery<IReadOnlyList<CountryDto>>;
internal sealed class ListCountriesHandler(IReadStore db) : IRequestHandler<ListCountriesQuery, IReadOnlyList<CountryDto>>
{
    public async Task<IReadOnlyList<CountryDto>> Handle(ListCountriesQuery q, CancellationToken ct) =>
        await db.Query<Country>().Where(c => !q.ActiveOnly || c.IsActive).OrderBy(c => c.Code)
            .Select(c => new CountryDto(c.Id, c.Code, c.Name, c.CurrencyCode, c.DefaultCulture, c.DefaultTimeZone, c.DateFormat, c.PhoneCode, c.WeekendDays,
                c.IdDocumentTypes, c.AddressFormat, c.PayrollRuleCode, c.StatutoryRulesJson, c.IsActive)).ToListAsync(ct);
}

[RequirePlatformAdmin]
public sealed record SaveCountryCommand(Guid? Id, string Code, LocalizedText Name, string CurrencyCode, string PhoneCode, string TimeZone, string Culture, string DateFormat,
    List<DayOfWeek> WeekendDays, List<string> IdDocumentTypes, string? PayrollRuleCode, string StatutoryRulesJson, bool IsActive = true) : ICommand<Guid>;
internal sealed class SaveCountryHandler(IRepository<Country> repo) : IRequestHandler<SaveCountryCommand, Guid>
{
    public async Task<Guid> Handle(SaveCountryCommand c, CancellationToken ct)
    {
        if (c.Id is null)
        {
            var country = Country.Create(c.Code, c.Name, c.CurrencyCode, c.PhoneCode, c.TimeZone, c.Culture, c.WeekendDays, c.IdDocumentTypes, c.PayrollRuleCode, c.StatutoryRulesJson, c.DateFormat);
            await repo.AddAsync(country, ct);
            return country.Id;
        }
        var e = await repo.GetRequiredAsync(c.Id.Value, ct);
        e.Update(c.Name, c.CurrencyCode, c.TimeZone, c.DateFormat, c.WeekendDays, c.IdDocumentTypes, c.StatutoryRulesJson, c.IsActive);
        return e.Id;
    }
}

// ======================= Custom fields (metadata engine) =======================
[Authenticated]
/// <param name="LegalEntityId">Only the fields that apply to this company (by company, region or country); takes precedence over <paramref name="CountryCode"/>.</param>
public sealed record ListCustomFieldsQuery(string EntityType, string? CountryCode = null, Guid? LegalEntityId = null) : IQuery<IReadOnlyList<CustomFieldDto>>;
internal sealed class ListCustomFieldsHandler(IReadStore db) : IRequestHandler<ListCustomFieldsQuery, IReadOnlyList<CustomFieldDto>>
{
    public async Task<IReadOnlyList<CustomFieldDto>> Handle(ListCustomFieldsQuery q, CancellationToken ct)
    {
        var list = await db.Query<CustomFieldDefinition>().Where(f => f.EntityType == q.EntityType).OrderBy(f => f.Section).ThenBy(f => f.Order).ToListAsync(ct);
        var scope = await CompanyApplicability.ForAsync(db, q.LegalEntityId, ct);
        return list.Where(f => scope is not null ? scope.Covers(f) : q.CountryCode is null || f.AppliesToCountry(q.CountryCode))
            .Select(f => new CustomFieldDto(f.Id, f.EntityType, f.Key, f.Label, f.FieldType, f.Section, f.IsRequired, f.IsSensitive, f.Order, f.LookupTypeCode, f.Options,
                f.ValidationRegex, f.CountryCodes, f.IsActive, f.LegalEntityIds, f.RegionIds)).ToList();
    }
}

[RequirePermission(Permissions.Organization.CustomFieldsManage)]
public sealed record SaveCustomFieldCommand(Guid? Id, string EntityType, string Key, LocalizedText Label, CustomFieldType FieldType, string? Section, bool IsRequired,
    bool IsSensitive, int Order, string? LookupTypeCode, List<CustomFieldOption>? Options, string? ValidationRegex, List<string>? CountryCodes, bool IsActive = true,
    List<Guid>? LegalEntityIds = null, List<Guid>? RegionIds = null) : ICommand<Guid>;
public sealed class SaveCustomFieldValidator : AbstractValidator<SaveCustomFieldCommand>
{
    public static readonly string[] SupportedEntities = ["Employee", "Asset", "LegalEntity", "Department", "LeaveRequest", "ServiceRequest", "Dependent"];
    public SaveCustomFieldValidator()
    {
        RuleFor(x => x.EntityType).Must(e => SupportedEntities.Contains(e)).WithMessage("Unsupported entity type.");
        RuleFor(x => x.Key).NotEmpty().MaximumLength(64).Matches("^[A-Za-z][A-Za-z0-9_]*$");
        RuleFor(x => x.Label).Must(l => l.ContainsKey("en")).WithMessage("An English label is required.");
        RuleFor(x => x.ValidationRegex).Must(BeValidRegex!).When(x => !string.IsNullOrEmpty(x.ValidationRegex)).WithMessage("Invalid regular expression.");
    }
    private static bool BeValidRegex(string pattern) { try { _ = new System.Text.RegularExpressions.Regex(pattern); return true; } catch (ArgumentException) { return false; } }
}
internal sealed class SaveCustomFieldHandler(IRepository<CustomFieldDefinition> repo, ITenantContext tenant) : IRequestHandler<SaveCustomFieldCommand, Guid>
{
    public async Task<Guid> Handle(SaveCustomFieldCommand c, CancellationToken ct)
    {
        if (c.Id is null)
        {
            if (await repo.AnyAsync(f => f.EntityType == c.EntityType && f.Key == c.Key, ct)) throw new ConflictException($"Field '{c.Key}' already exists on {c.EntityType}.");
            var f = CustomFieldDefinition.Create(tenant.RequireTenantId(), c.EntityType, c.Key, c.Label, c.FieldType, c.IsRequired, c.Order, c.Section, c.LookupTypeCode,
                c.Options, c.ValidationRegex, c.CountryCodes, c.IsSensitive);
            f.SetAppliesTo(c.LegalEntityIds, c.RegionIds);
            await repo.AddAsync(f, ct);
            return f.Id;
        }
        var e = await repo.GetRequiredAsync(c.Id.Value, ct);
        e.Update(c.Label, c.IsRequired, c.Order, c.Section, c.Options ?? [], c.ValidationRegex, c.CountryCodes ?? [], c.IsSensitive, c.IsActive);
        e.SetAppliesTo(c.LegalEntityIds, c.RegionIds);
        return e.Id;
    }
}

[RequirePermission(Permissions.Organization.CustomFieldsManage)]
public sealed record DeleteCustomFieldCommand(Guid Id) : ICommand;
internal sealed class DeleteCustomFieldHandler(IRepository<CustomFieldDefinition> repo) : IRequestHandler<DeleteCustomFieldCommand>
{
    public async Task Handle(DeleteCustomFieldCommand c, CancellationToken ct) => repo.Remove(await repo.GetRequiredAsync(c.Id, ct));
}

/// <summary>Validates custom field values against definitions (required, type, regex, options).</summary>
public interface ICustomFieldValidator
{
    /// <param name="legalEntityId">When given, the fields that apply to this company (by company, region or country) instead of by <paramref name="countryCode"/>.</param>
    Task<string> ValidateAndNormalizeAsync(string entityType, string? countryCode, string? json, CancellationToken ct, Guid? legalEntityId = null);
}

internal sealed class CustomFieldValidator(IReadStore db) : ICustomFieldValidator
{
    public async Task<string> ValidateAndNormalizeAsync(string entityType, string? countryCode, string? json, CancellationToken ct, Guid? legalEntityId = null)
    {
        var scope = await CompanyApplicability.ForAsync(db, legalEntityId, ct);
        var defs = (await db.Query<CustomFieldDefinition>().Where(f => f.EntityType == entityType && f.IsActive).ToListAsync(ct))
            .Where(f => scope is not null ? scope.Covers(f) : f.AppliesToCountry(countryCode)).ToList();
        var input = string.IsNullOrWhiteSpace(json) ? new System.Text.Json.Nodes.JsonObject() : System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject
            ?? throw new DomainException("Custom fields must be a JSON object.");
        var output = new System.Text.Json.Nodes.JsonObject();
        var errors = new List<string>();
        foreach (var def in defs)
        {
            input.TryGetPropertyValue(def.Key, out var node);
            var str = node?.ToString();
            if (string.IsNullOrWhiteSpace(str))
            {
                if (def.IsRequired) errors.Add($"{def.Label.Resolve("en")} is required.");
                continue;
            }
            switch (def.FieldType)
            {
                case CustomFieldType.Number when !long.TryParse(str, out _):
                case CustomFieldType.Decimal when !decimal.TryParse(str, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out _):
                    errors.Add($"{def.Label.Resolve("en")} must be a number."); continue;
                case CustomFieldType.Date when !DateOnly.TryParse(str, System.Globalization.CultureInfo.InvariantCulture, out _):
                    errors.Add($"{def.Label.Resolve("en")} must be a date."); continue;
                case CustomFieldType.Boolean when !bool.TryParse(str, out _):
                    errors.Add($"{def.Label.Resolve("en")} must be true or false."); continue;
                case CustomFieldType.Lookup when def.Options.Count > 0 && def.Options.All(o => o.Value != str):
                    errors.Add($"{def.Label.Resolve("en")} has an invalid option."); continue;
            }
            if (def.ValidationRegex is not null && !System.Text.RegularExpressions.Regex.IsMatch(str, def.ValidationRegex, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(200)))
            {
                errors.Add($"{def.Label.Resolve("en")} has an invalid format."); continue;
            }
            output[def.Key] = node!.DeepClone();
        }
        if (errors.Count > 0) throw new DomainException(string.Join(" ", errors), "custom_field_invalid");
        return output.ToJsonString();
    }
}
