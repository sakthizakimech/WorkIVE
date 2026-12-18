using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Payroll;

public sealed record TaxProfileDto(
    Guid? Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, string CountryCode, int TaxYear, string TaxYearLabel,
    string? UkTaxCode, IReadOnlyList<string> UkStudentLoanPlans,
    IndiaTaxRegime IndiaRegime, IReadOnlyDictionary<string, decimal> IndiaDeclarations, TaxDeclarationStatus DeclarationStatus, string? ReviewNote,
    DateTime? SubmittedAt, DateTime? ReviewedAt,
    UsFilingStatus UsFilingStatus, decimal UsDependentsCredit, decimal UsOtherIncome, decimal UsDeductions, decimal UsExtraWithholding);

/// <summary>Tax-year arithmetic shared by the profile screens and the payroll calculator.</summary>
public static class TaxYears
{
    public static int StartMonth(IPayrollCountryRuleRegistry rules, string countryCode) => rules.Resolve(countryCode)?.TaxYearStartMonth ?? 1;

    public static int Of(int startMonth, DateOnly date) => date.Month >= startMonth ? date.Year : date.Year - 1;

    public static string Label(int startMonth, int taxYear) => startMonth == 1 ? taxYear.ToString() : $"{taxYear}-{(taxYear + 1) % 100:00}";
}

internal static class TaxProfileMapping
{
    public static TaxProfileDto ToDto(Employee e, EmployeeTaxProfile? p, int taxYear, int startMonth) => p is null
        ? new(null, e.Id, e.EmployeeNumber, e.DisplayName, e.CountryCode, taxYear, TaxYears.Label(startMonth, taxYear), null, [], IndiaTaxRegime.New,
            new Dictionary<string, decimal>(), TaxDeclarationStatus.Draft, null, null, null, UsFilingStatus.Single, 0, 0, 0, 0)
        : new(p.Id, e.Id, e.EmployeeNumber, e.DisplayName, e.CountryCode, taxYear, TaxYears.Label(startMonth, taxYear), p.UkTaxCode,
            p.UkStudentLoanPlans?.Split(',') ?? [], p.IndiaRegime, p.IndiaDeclarations(), p.DeclarationStatus, p.ReviewNote, p.SubmittedAt, p.ReviewedAt,
            p.UsFilingStatus, p.UsDependentsCredit, p.UsOtherIncome, p.UsDeductions, p.UsExtraWithholding);
}

// ---------- Self-service ----------

/// <summary>The signed-in employee's tax profile for a tax year (the current one by default); a blank profile when none is saved.</summary>
[Authenticated, RequireModule(Modules.Payroll)]
public sealed record GetMyTaxProfileQuery(int? TaxYear) : IQuery<TaxProfileDto>;

internal sealed class GetMyTaxProfileHandler(IReadStore db, ICurrentUser user, IPayrollCountryRuleRegistry rules, IClock clock) : IRequestHandler<GetMyTaxProfileQuery, TaxProfileDto>
{
    public async Task<TaxProfileDto> Handle(GetMyTaxProfileQuery q, CancellationToken ct)
    {
        var id = user.RequireEmployeeId();
        var e = await db.Query<Employee>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Employee", id);
        var start = TaxYears.StartMonth(rules, e.CountryCode);
        var year = q.TaxYear ?? TaxYears.Of(start, DateOnly.FromDateTime(clock.UtcNow));
        var p = await db.Query<EmployeeTaxProfile>().FirstOrDefaultAsync(x => x.EmployeeId == id && x.TaxYear == year, ct);
        return TaxProfileMapping.ToDto(e, p, year, start);
    }
}

/// <summary>
/// The employee's own entries: the Indian regime and investment declaration, and the US W-4. The UK tax code and student loans come from
/// HMRC notices, so payroll sets them. <paramref name="Submit"/> sends the Indian declaration to payroll for verification.
/// </summary>
[Authenticated, RequireModule(Modules.Payroll)]
public sealed record SaveMyTaxProfileCommand(
    int TaxYear, IndiaTaxRegime IndiaRegime, Dictionary<string, decimal>? IndiaDeclarations,
    UsFilingStatus UsFilingStatus, decimal UsDependentsCredit, decimal UsOtherIncome, decimal UsDeductions, decimal UsExtraWithholding, bool Submit) : ICommand<Guid>;

public sealed class SaveMyTaxProfileValidator : AbstractValidator<SaveMyTaxProfileCommand>
{
    public SaveMyTaxProfileValidator()
    {
        RuleFor(x => x.TaxYear).InclusiveBetween(2000, 2100);
        RuleFor(x => x.UsDependentsCredit).InclusiveBetween(0, 1_000_000);
        RuleFor(x => x.UsOtherIncome).InclusiveBetween(0, 100_000_000);
        RuleFor(x => x.UsDeductions).InclusiveBetween(0, 100_000_000);
        RuleFor(x => x.UsExtraWithholding).InclusiveBetween(0, 1_000_000);
    }
}

internal sealed class SaveMyTaxProfileHandler(IRepository<EmployeeTaxProfile> repo, IReadStore db, ICurrentUser user, ITenantContext tenant, IClock clock, IAccessService access)
    : IRequestHandler<SaveMyTaxProfileCommand, Guid>
{
    public async Task<Guid> Handle(SaveMyTaxProfileCommand c, CancellationToken ct)
    {
        await access.EnsurePermissionAsync(Permissions.Ess.ProfileView, ct);
        var id = user.RequireEmployeeId();
        var e = await db.Query<Employee>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Employee", id);
        var p = await TaxProfileStore.GetOrCreateAsync(repo, tenant.RequireTenantId(), id, c.TaxYear, ct);
        if (e.CountryCode == "IN")
        {
            if (p.DeclarationStatus == TaxDeclarationStatus.Verified && !c.Submit)
                throw new DomainException("This declaration is verified. Change it and submit it again for verification.", "declaration_verified");
            p.SetIndia(c.IndiaRegime, c.IndiaDeclarations ?? []);
            if (c.Submit) p.SubmitDeclaration(clock.UtcNow);
        }
        if (e.CountryCode == "US") p.SetUs(c.UsFilingStatus, c.UsDependentsCredit, c.UsOtherIncome, c.UsDeductions, c.UsExtraWithholding);
        return p.Id;
    }
}

internal static class TaxProfileStore
{
    public static async Task<EmployeeTaxProfile> GetOrCreateAsync(IRepository<EmployeeTaxProfile> repo, Guid tenantId, Guid employeeId, int taxYear, CancellationToken ct)
    {
        var p = await repo.FirstOrDefaultAsync(new AdHocSpecification<EmployeeTaxProfile>(x => x.EmployeeId == employeeId && x.TaxYear == taxYear), ct);
        if (p is not null) return p;
        p = EmployeeTaxProfile.Create(tenantId, employeeId, taxYear);
        await repo.AddAsync(p, ct);
        return p;
    }
}

// ---------- Payroll ----------

public sealed record TaxProfileRow(
    Guid EmployeeId, string EmployeeNumber, string EmployeeName, string CountryCode, Guid? ProfileId, string? UkTaxCode, string? UkStudentLoanPlans,
    IndiaTaxRegime? IndiaRegime, TaxDeclarationStatus? DeclarationStatus, decimal DeclaredTotal, UsFilingStatus? UsFilingStatus, DateTime? SubmittedAt);

/// <summary>Employees of a country (GB, IN or US) in the caller's scope, with their profile for the tax year.</summary>
[RequirePermission(Permissions.Payroll.TaxProfileManage), RequireModule(Modules.Payroll)]
public sealed record ListTaxProfilesQuery(string CountryCode, int? TaxYear, TaxDeclarationStatus? Status, string? Search, int Page = 1, int PageSize = 50)
    : IQuery<PagedResult<TaxProfileRow>>;

internal sealed class ListTaxProfilesHandler(IReadStore db, IAccessService access, IPayrollCountryRuleRegistry rules, IClock clock)
    : IRequestHandler<ListTaxProfilesQuery, PagedResult<TaxProfileRow>>
{
    public async Task<PagedResult<TaxProfileRow>> Handle(ListTaxProfilesQuery q, CancellationToken ct)
    {
        var country = q.CountryCode.ToUpperInvariant();
        var year = q.TaxYear ?? TaxYears.Of(TaxYears.StartMonth(rules, country), DateOnly.FromDateTime(clock.UtcNow));
        var scoped = await access.ScopedEmployeeIdsAsync(Permissions.Payroll.TaxProfileManage, ct);
        var employees = db.Query<Employee>().Where(e => scoped.Contains(e.Id) && e.CountryCode == country && e.Status != EmploymentStatus.Terminated);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            employees = employees.Where(e => e.DisplayName.Contains(s) || e.EmployeeNumber.Contains(s));
        }
        var rows = from e in employees
                   join p in db.Query<EmployeeTaxProfile>().Where(p => p.TaxYear == year) on e.Id equals p.EmployeeId into pj
                   from p in pj.DefaultIfEmpty()
                   select new { e.Id, e.EmployeeNumber, e.DisplayName, e.CountryCode, Profile = p };
        if (q.Status is { } status)
            rows = status == TaxDeclarationStatus.Draft
                ? rows.Where(r => r.Profile == null || r.Profile.DeclarationStatus == status)
                : rows.Where(r => r.Profile != null && r.Profile.DeclarationStatus == status);
        var total = await rows.CountAsync(ct);
        var page = await rows.OrderBy(r => r.EmployeeNumber).Skip((Math.Max(1, q.Page) - 1) * q.PageSize).Take(Math.Clamp(q.PageSize, 1, 200)).ToListAsync(ct);
        var items = page.Select(r => new TaxProfileRow(r.Id, r.EmployeeNumber, r.DisplayName, r.CountryCode, r.Profile?.Id, r.Profile?.UkTaxCode, r.Profile?.UkStudentLoanPlans,
            r.Profile?.IndiaRegime, r.Profile?.DeclarationStatus, r.Profile?.IndiaDeclarations().Where(d => d.Key != IndiaDeclarationSections.MetroCity && d.Key != IndiaDeclarationSections.RentPaid).Sum(d => d.Value) ?? 0,
            r.Profile?.UsFilingStatus, r.Profile?.SubmittedAt)).ToList();
        return new PagedResult<TaxProfileRow>(items, total, q.Page, q.PageSize);
    }
}

[RequirePermission(Permissions.Payroll.TaxProfileManage), RequireModule(Modules.Payroll)]
public sealed record GetTaxProfileQuery(Guid EmployeeId, int? TaxYear) : IQuery<TaxProfileDto>;

internal sealed class GetTaxProfileHandler(IReadStore db, IAccessService access, IPayrollCountryRuleRegistry rules, IClock clock) : IRequestHandler<GetTaxProfileQuery, TaxProfileDto>
{
    public async Task<TaxProfileDto> Handle(GetTaxProfileQuery q, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(q.EmployeeId, Permissions.Payroll.TaxProfileManage, ct);
        var e = await db.Query<Employee>().FirstOrDefaultAsync(x => x.Id == q.EmployeeId, ct) ?? throw new NotFoundException("Employee", q.EmployeeId);
        var start = TaxYears.StartMonth(rules, e.CountryCode);
        var year = q.TaxYear ?? TaxYears.Of(start, DateOnly.FromDateTime(clock.UtcNow));
        var p = await db.Query<EmployeeTaxProfile>().FirstOrDefaultAsync(x => x.EmployeeId == q.EmployeeId && x.TaxYear == year, ct);
        return TaxProfileMapping.ToDto(e, p, year, start);
    }
}

/// <summary>Payroll sets any part of a profile: the UK tax code and student loans from HMRC notices, the W-4, or the Indian regime and declaration.</summary>
[RequirePermission(Permissions.Payroll.TaxProfileManage), RequireModule(Modules.Payroll)]
public sealed record SaveTaxProfileCommand(
    Guid EmployeeId, int TaxYear, string? UkTaxCode, List<string>? UkStudentLoanPlans,
    IndiaTaxRegime IndiaRegime, Dictionary<string, decimal>? IndiaDeclarations,
    UsFilingStatus UsFilingStatus, decimal UsDependentsCredit, decimal UsOtherIncome, decimal UsDeductions, decimal UsExtraWithholding) : ICommand<Guid>;

public sealed class SaveTaxProfileValidator : AbstractValidator<SaveTaxProfileCommand>
{
    public SaveTaxProfileValidator()
    {
        RuleFor(x => x.TaxYear).InclusiveBetween(2000, 2100);
        RuleFor(x => x.UkTaxCode).MaximumLength(16);
        RuleFor(x => x.UsExtraWithholding).GreaterThanOrEqualTo(0);
    }
}

internal sealed class SaveTaxProfileHandler(IRepository<EmployeeTaxProfile> repo, IReadStore db, IAccessService access, ITenantContext tenant)
    : IRequestHandler<SaveTaxProfileCommand, Guid>
{
    public async Task<Guid> Handle(SaveTaxProfileCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Payroll.TaxProfileManage, ct);
        var e = await db.Query<Employee>().FirstOrDefaultAsync(x => x.Id == c.EmployeeId, ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        var p = await TaxProfileStore.GetOrCreateAsync(repo, tenant.RequireTenantId(), e.Id, c.TaxYear, ct);
        switch (e.CountryCode)
        {
            case "GB": p.SetUk(c.UkTaxCode, c.UkStudentLoanPlans); break;
            case "IN": p.SetIndia(c.IndiaRegime, c.IndiaDeclarations ?? []); break;
            case "US": p.SetUs(c.UsFilingStatus, c.UsDependentsCredit, c.UsOtherIncome, c.UsDeductions, c.UsExtraWithholding); break;
            default: throw new DomainException($"Tax profiles apply to UK, Indian and US employees; this employee is in {e.CountryCode}.", "country_not_supported");
        }
        return p.Id;
    }
}

/// <summary>Verifies or rejects a submitted Indian investment declaration.</summary>
[RequirePermission(Permissions.Payroll.TaxProfileManage), RequireModule(Modules.Payroll)]
public sealed record ReviewTaxDeclarationCommand(Guid ProfileId, bool Verified, string? Note) : ICommand;

internal sealed class ReviewTaxDeclarationHandler(IRepository<EmployeeTaxProfile> repo, IAccessService access, IClock clock) : IRequestHandler<ReviewTaxDeclarationCommand>
{
    public async Task Handle(ReviewTaxDeclarationCommand c, CancellationToken ct)
    {
        var p = await repo.GetRequiredAsync(c.ProfileId, ct);
        await access.EnsureCanAccessEmployeeAsync(p.EmployeeId, Permissions.Payroll.TaxProfileManage, ct);
        p.Review(c.Verified, c.Note, clock.UtcNow);
    }
}

// ======================= Statutory details =======================
public sealed record StatutoryDetailsDto(Guid EmployeeId, string CountryCode, DateOnly HireDate, DateOnly? PensionRegistrationDate, SgShgFund SgShgFund, SgPassType SgPassType);

/// <summary>Scheme registration date (GOSI / GPSSA rates), Singapore Self-Help Group fund and work pass of an employee.</summary>
[RequirePermission(Permissions.Payroll.TaxProfileManage, Permissions.Payroll.View)]
public sealed record GetStatutoryDetailsQuery(Guid EmployeeId) : IQuery<StatutoryDetailsDto>;

[RequirePermission(Permissions.Payroll.TaxProfileManage)]
public sealed record SaveStatutoryDetailsCommand(Guid EmployeeId, DateOnly? PensionRegistrationDate, SgShgFund SgShgFund, SgPassType SgPassType) : ICommand;

internal sealed class GetStatutoryDetailsHandler(IReadStore db, IAccessService access) : IRequestHandler<GetStatutoryDetailsQuery, StatutoryDetailsDto>
{
    public async Task<StatutoryDetailsDto> Handle(GetStatutoryDetailsQuery q, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(q.EmployeeId, Permissions.Employees.View, ct);
        return await db.Query<Employee>().Where(e => e.Id == q.EmployeeId)
            .Select(e => new StatutoryDetailsDto(e.Id, e.CountryCode, e.HireDate, e.PensionRegistrationDate, e.SgShgFund, e.SgPassType))
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Employee", q.EmployeeId);
    }
}

internal sealed class SaveStatutoryDetailsHandler(IRepository<Employee> employees, IAccessService access) : IRequestHandler<SaveStatutoryDetailsCommand>
{
    public async Task Handle(SaveStatutoryDetailsCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Payroll.TaxProfileManage, ct);
        var e = await employees.FirstOrDefaultAsync(new AdHocSpecification<Employee>(x => x.Id == c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        e.SetStatutoryDetails(c.PensionRegistrationDate, c.SgShgFund, c.SgPassType);
    }
}
