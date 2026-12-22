using System.Globalization;
using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Leave;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Payroll;

// ======================= Gratuity rules master =======================
public sealed record GratuityRuleDto(Guid Id, string Code, string Name, string CountryCode, Guid? LegalEntityId, string? LegalEntityName, DateOnly EffectiveFrom,
    List<string> BaseComponents, GratuityDayBasis DayBasis, decimal MinServiceYears, decimal? CapMonths, List<GratuitySlab> Slabs, List<GratuityFactor> ResignationFactors,
    bool ExcludeUnpaidLeave, bool IsActive);

[RequirePermission(Permissions.Payroll.View, Permissions.Payroll.SettlementManage, Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll)]
public sealed record ListGratuityRulesQuery : IQuery<IReadOnlyList<GratuityRuleDto>>;

internal sealed class ListGratuityRulesHandler(IReadStore db) : IRequestHandler<ListGratuityRulesQuery, IReadOnlyList<GratuityRuleDto>>
{
    public async Task<IReadOnlyList<GratuityRuleDto>> Handle(ListGratuityRulesQuery q, CancellationToken ct)
    {
        var names = await db.Query<LegalEntity>().ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        return (await db.Query<GratuityRule>().ToListAsync(ct)).OrderBy(r => r.CountryCode).ThenBy(r => r.Code).ThenByDescending(r => r.EffectiveFrom)
            .Select(r => new GratuityRuleDto(r.Id, r.Code, r.Name, r.CountryCode, r.LegalEntityId, r.LegalEntityId is null ? null : names.GetValueOrDefault(r.LegalEntityId.Value),
                r.EffectiveFrom, r.BaseComponents, r.DayBasis, r.MinServiceYears, r.CapMonths, r.Slabs, r.ResignationFactors, r.ExcludeUnpaidLeave, r.IsActive)).ToList();
    }
}

[RequirePermission(Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll)]
public sealed record SaveGratuityRuleCommand(Guid? Id, string Code, string Name, string CountryCode, Guid? LegalEntityId, DateOnly EffectiveFrom, List<string>? BaseComponents,
    GratuityDayBasis DayBasis, decimal MinServiceYears, decimal? CapMonths, List<GratuitySlab> Slabs, List<GratuityFactor>? ResignationFactors, bool ExcludeUnpaidLeave = true,
    bool IsActive = true) : ICommand<Guid>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

public sealed class SaveGratuityRuleValidator : AbstractValidator<SaveGratuityRuleCommand>
{
    public SaveGratuityRuleValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30).Matches("^[A-Za-z0-9_-]+$");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.CountryCode).NotEmpty().Length(2);
        RuleFor(x => x.Slabs).NotEmpty();
    }
}

internal sealed class SaveGratuityRuleHandler(IRepository<GratuityRule> repo, IReadStore db, ITenantContext tenant) : IRequestHandler<SaveGratuityRuleCommand, Guid>
{
    public async Task<Guid> Handle(SaveGratuityRuleCommand c, CancellationToken ct)
    {
        var country = c.CountryCode.ToUpperInvariant();
        if (c.LegalEntityId is { } le && !await db.Query<LegalEntity>().AnyAsync(l => l.Id == le && l.CountryCode == country, ct))
            throw new DomainException("The company is not in this country.", "company_country_mismatch");
        var codes = (await db.Query<PayComponent>().Select(p => p.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknown = (c.BaseComponents ?? []).Where(b => !string.IsNullOrWhiteSpace(b) && !codes.Contains(b.Trim())).ToList();
        if (unknown.Count > 0) throw new DomainException($"Unknown pay components: {string.Join(", ", unknown)}.", "unknown_component");
        GratuityRule rule;
        if (c.Id is { } id) rule = await repo.GetRequiredAsync(id, ct);
        else
        {
            var code = c.Code.Trim().ToUpperInvariant();
            if (await repo.AnyAsync(r => r.Code == code && r.CountryCode == country && r.LegalEntityId == c.LegalEntityId && r.EffectiveFrom == c.EffectiveFrom, ct))
                throw new ConflictException("A rule with this code, scope and date already exists.");
            rule = GratuityRule.Create(tenant.RequireTenantId(), code, c.Name, country, c.LegalEntityId, c.EffectiveFrom);
            await repo.AddAsync(rule, ct);
        }
        rule.Update(c.Name, c.EffectiveFrom, c.BaseComponents, c.DayBasis, c.MinServiceYears, c.CapMonths, c.Slabs, c.ResignationFactors, c.ExcludeUnpaidLeave, c.IsActive);
        return rule.Id;
    }
}

[RequirePermission(Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll)]
public sealed record DeleteGratuityRuleCommand(Guid Id) : ICommand;

internal sealed class DeleteGratuityRuleHandler(IRepository<GratuityRule> repo, IAccessService access) : IRequestHandler<DeleteGratuityRuleCommand>
{
    public async Task Handle(DeleteGratuityRuleCommand c, CancellationToken ct)
    {
        var r = await repo.GetRequiredAsync(c.Id, ct);
        await access.EnsureLegalEntityAsync(r.LegalEntityId, [Permissions.Payroll.ComponentManage], ct);
        repo.Remove(r);
    }
}

// ======================= Opening balances =======================
public sealed record GratuityOpeningDto(Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, Guid LegalEntityId, DateOnly AsOfDate, decimal AccruedAmount,
    decimal AlreadyPaid, DateOnly? ServiceFrom, string? Notes);

[RequirePermission(Permissions.Payroll.SettlementManage), RequireModule(Modules.Payroll)]
public sealed record ListGratuityOpeningsQuery(Guid? LegalEntityId = null) : IQuery<IReadOnlyList<GratuityOpeningDto>>;

internal sealed class ListGratuityOpeningsHandler(IReadStore db, IAccessService access) : IRequestHandler<ListGratuityOpeningsQuery, IReadOnlyList<GratuityOpeningDto>>
{
    public async Task<IReadOnlyList<GratuityOpeningDto>> Handle(ListGratuityOpeningsQuery q, CancellationToken ct)
    {
        var filter = await access.EmployeeFilterAsync(Permissions.Payroll.SettlementManage, ct);
        var people = db.Query<Employee>().Where(filter);
        if (q.LegalEntityId is { } le) people = people.Where(e => e.LegalEntityId == le);
        return await (from o in db.Query<GratuityOpening>()
                      join e in people on o.EmployeeId equals e.Id
                      orderby e.EmployeeNumber
                      select new GratuityOpeningDto(o.Id, e.Id, e.EmployeeNumber, e.DisplayName, e.LegalEntityId, o.AsOfDate, o.AccruedAmount, o.AlreadyPaid, o.ServiceFrom, o.Notes))
            .ToListAsync(ct);
    }
}

[RequirePermission(Permissions.Payroll.SettlementManage), RequireModule(Modules.Payroll)]
public sealed record SaveGratuityOpeningCommand(Guid EmployeeId, DateOnly AsOfDate, decimal AccruedAmount, decimal AlreadyPaid, DateOnly? ServiceFrom, string? Notes) : ICommand<Guid>;

internal sealed class SaveGratuityOpeningHandler(IRepository<GratuityOpening> repo, IAccessService access, ITenantContext tenant) : IRequestHandler<SaveGratuityOpeningCommand, Guid>
{
    public async Task<Guid> Handle(SaveGratuityOpeningCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Payroll.SettlementManage, ct);
        return (await Upsert(repo, tenant.RequireTenantId(), c.EmployeeId, ct, o => o.Set(c.AsOfDate, c.AccruedAmount, c.AlreadyPaid, c.ServiceFrom, c.Notes))).Id;
    }

    internal static async Task<GratuityOpening> Upsert(IRepository<GratuityOpening> repo, Guid tenantId, Guid employeeId, CancellationToken ct, Action<GratuityOpening> apply)
    {
        var o = await repo.FirstOrDefaultAsync(new AdHocSpecification<GratuityOpening>(x => x.EmployeeId == employeeId), ct);
        if (o is null)
        {
            o = GratuityOpening.Create(tenantId, employeeId);
            apply(o);
            await repo.AddAsync(o, ct);
        }
        else apply(o);
        return o;
    }
}

[RequirePermission(Permissions.Payroll.SettlementManage), RequireModule(Modules.Payroll)]
public sealed record DeleteGratuityOpeningCommand(Guid Id) : ICommand;

internal sealed class DeleteGratuityOpeningHandler(IRepository<GratuityOpening> repo, IAccessService access) : IRequestHandler<DeleteGratuityOpeningCommand>
{
    public async Task Handle(DeleteGratuityOpeningCommand c, CancellationToken ct)
    {
        var o = await repo.GetRequiredAsync(c.Id, ct);
        await access.EnsureCanAccessEmployeeAsync(o.EmployeeId, Permissions.Payroll.SettlementManage, ct);
        repo.Remove(o);
    }
}

/// <summary>Columns: EmployeeNumber, AsOfDate, AccruedAmount, AlreadyPaid, ServiceFrom (optional), Notes (optional).</summary>
[RequirePermission(Permissions.Payroll.SettlementManage), RequireModule(Modules.Payroll)]
public sealed record ImportGratuityOpeningsCommand(string FileName, byte[] Content) : ICommand<ImportResultDto>;

internal sealed class ImportGratuityOpeningsHandler(IRepository<GratuityOpening> repo, IReadStore db, ISpreadsheetService sheets, IAccessService access, ITenantContext tenant)
    : IRequestHandler<ImportGratuityOpeningsCommand, ImportResultDto>
{
    public async Task<ImportResultDto> Handle(ImportGratuityOpeningsCommand c, CancellationToken ct)
    {
        using var stream = new MemoryStream(c.Content);
        var rows = sheets.Read(stream, c.FileName);
        var numbers = rows.Select(r => r.GetValueOrDefault("EmployeeNumber")).Where(n => n is not null).Distinct().ToList();
        var scoped = await access.ScopedEmployeeIdsAsync(Permissions.Payroll.SettlementManage, ct);
        var employees = await db.Query<Employee>().Where(e => numbers.Contains(e.EmployeeNumber) && scoped.Contains(e.Id)).ToDictionaryAsync(e => e.EmployeeNumber, e => e.Id, ct);
        var errors = new List<string>();
        var imported = 0;
        static bool Money(string? v, out decimal d) => decimal.TryParse(string.IsNullOrWhiteSpace(v) ? "0" : v, NumberStyles.Number, CultureInfo.InvariantCulture, out d);
        static bool Date(string? v, out DateOnly d)
        {
            d = default;
            if (string.IsNullOrWhiteSpace(v)) return false;
            if (DateOnly.TryParse(v, CultureInfo.InvariantCulture, out d)) return true;
            if (DateTime.TryParse(v, CultureInfo.InvariantCulture, out var dt)) { d = DateOnly.FromDateTime(dt); return true; }
            if (double.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var serial)) { d = DateOnly.FromDateTime(DateTime.FromOADate(serial)); return true; }
            return false;
        }
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var line = i + 2;
            var number = r.GetValueOrDefault("EmployeeNumber");
            if (number is null || !employees.TryGetValue(number, out var empId)) { errors.Add($"Row {line}: unknown employee '{number}'."); continue; }
            if (!Date(r.GetValueOrDefault("AsOfDate"), out var asOf)) { errors.Add($"Row {line}: invalid AsOfDate."); continue; }
            if (!Money(r.GetValueOrDefault("AccruedAmount"), out var accrued) || !Money(r.GetValueOrDefault("AlreadyPaid"), out var paid)) { errors.Add($"Row {line}: invalid amount."); continue; }
            DateOnly? from = null;
            var fromText = r.GetValueOrDefault("ServiceFrom");
            if (!string.IsNullOrWhiteSpace(fromText))
            {
                if (!Date(fromText, out var f)) { errors.Add($"Row {line}: invalid ServiceFrom."); continue; }
                from = f;
            }
            try
            {
                await SaveGratuityOpeningHandler.Upsert(repo, tenant.RequireTenantId(), empId, ct, o => o.Set(asOf, accrued, paid, from, r.GetValueOrDefault("Notes")));
                imported++;
            }
            catch (DomainException ex) { errors.Add($"Row {line}: {ex.Message}"); }
        }
        return new ImportResultDto(imported, errors);
    }
}

// ======================= Monthly provisions =======================
public sealed record ProvisionRunResultDto(int Employees, decimal GratuityClosing, decimal GratuityMovement, decimal LeaveClosing, decimal LeaveMovement, IReadOnlyList<string> Warnings);

/// <summary>
/// Month-end gratuity and leave liabilities of a company's employees, replacing any earlier figures for the month. Gratuity is the award due
/// if the employer ended employment at month end (net of amounts already paid); leave is unused paid leave at the daily basic rate.
/// The movement is the change from the previous month, or from the gratuity opening balance.
/// </summary>
[RequirePermission(Permissions.Payroll.Run), RequireModule(Modules.Payroll)]
public sealed record RunProvisionsCommand(Guid LegalEntityId, int Year, int Month) : ICommand<ProvisionRunResultDto>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

public sealed class RunProvisionsValidator : AbstractValidator<RunProvisionsCommand>
{
    public RunProvisionsValidator()
    {
        RuleFor(x => x.Year).InclusiveBetween(2000, 2100);
        RuleFor(x => x.Month).InclusiveBetween(1, 12);
    }
}

internal sealed class RunProvisionsHandler(IRepository<ProvisionEntry> repo, IReadStore db, IPayrollCalculator calculator, ILeaveBalanceService balances,
    ISettingsResolver settings, ITenantContext tenant) : IRequestHandler<RunProvisionsCommand, ProvisionRunResultDto>
{
    public async Task<ProvisionRunResultDto> Handle(RunProvisionsCommand c, CancellationToken ct)
    {
        var le = await db.Query<LegalEntity>().FirstOrDefaultAsync(l => l.Id == c.LegalEntityId, ct) ?? throw new NotFoundException("LegalEntity", c.LegalEntityId);
        var end = new DateOnly(c.Year, c.Month, DateTime.DaysInMonth(c.Year, c.Month));
        var key = c.Year * 12 + c.Month;
        foreach (var old in await repo.ListAsync(new AdHocSpecification<ProvisionEntry>(p => p.LegalEntityId == le.Id && p.Year == c.Year && p.Month == c.Month), ct)) repo.Remove(old);

        var people = await db.Query<Employee>().Include(e => e.SalaryHistory).ThenInclude(s => s.Components).Include(e => e.Contracts)
            .Where(e => e.LegalEntityId == le.Id && e.HireDate <= end && (e.LastWorkingDate == null || e.LastWorkingDate > end)).ToListAsync(ct);
        var ids = people.Select(p => p.Id).ToList();
        var previous = (await db.Query<ProvisionEntry>().Where(p => ids.Contains(p.EmployeeId) && p.Year * 12 + p.Month < key).ToListAsync(ct))
            .GroupBy(p => (p.EmployeeId, p.Kind)).ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.Year * 12 + p.Month).First().Closing);
        var openings = await db.Query<GratuityOpening>().Where(o => ids.Contains(o.EmployeeId) && o.AsOfDate <= end).ToDictionaryAsync(o => o.EmployeeId, ct);
        var cfg = await settings.GetAsync<PayrollSettings>("payroll.general", new SettingContext(le.CountryCode, le.Id), ct);

        var warnings = new List<string>();
        var entries = new List<ProvisionEntry>();
        foreach (var e in people)
        {
            var salary = e.CurrentSalary(end);
            if (salary is null) { warnings.Add($"{e.EmployeeNumber}: no salary on {end:yyyy-MM-dd}."); continue; }
            var tenantId = tenant.RequireTenantId();
            var eos = await calculator.EndOfServiceAsync(e, end, TerminationType.Termination, ct);
            var gPrev = previous.TryGetValue((e.Id, ProvisionKind.Gratuity), out var gp) ? gp : openings.GetValueOrDefault(e.Id)?.AccruedAmount ?? 0;
            entries.Add(ProvisionEntry.Create(tenantId, le.Id, e.Id, c.Year, c.Month, ProvisionKind.Gratuity, eos.Amount, gPrev, salary.Currency, e.DepartmentId, e.CostCenterId, eos.Breakdown));

            var dailyBasic = salary.AmountOf(cfg.OvertimeBaseComponent) * 12m / 365m;
            var days = (await balances.GetBalancesAsync(e.Id, c.Year, "en", ct)).Where(b => b.IsPaid && b.IsBalanceTracked && b.Available > 0).Sum(b => b.Available);
            var leave = Math.Round(dailyBasic * days, cfg.RoundingDecimals);
            var lPrev = previous.GetValueOrDefault((e.Id, ProvisionKind.Leave));
            entries.Add(ProvisionEntry.Create(tenantId, le.Id, e.Id, c.Year, c.Month, ProvisionKind.Leave, leave, lPrev, salary.Currency, e.DepartmentId, e.CostCenterId,
                $"{days:0.##} day(s) × daily basic {dailyBasic:N2}"));
        }
        await repo.AddRangeAsync(entries, ct);
        decimal Sum(ProvisionKind k, Func<ProvisionEntry, decimal> f) => entries.Where(x => x.Kind == k).Sum(f);
        return new ProvisionRunResultDto(people.Count - warnings.Count, Sum(ProvisionKind.Gratuity, x => x.Closing), Sum(ProvisionKind.Gratuity, x => x.Movement),
            Sum(ProvisionKind.Leave, x => x.Closing), Sum(ProvisionKind.Leave, x => x.Movement), warnings);
    }
}

public sealed record ProvisionRowDto(Guid EmployeeId, string EmployeeNumber, string EmployeeName, string? Department, string Currency,
    decimal GratuityClosing, decimal GratuityMovement, decimal LeaveClosing, decimal LeaveMovement, string? GratuityBasis, string? LeaveBasis);

[RequirePermission(Permissions.Payroll.View), RequireModule(Modules.Payroll)]
public sealed record GetProvisionsQuery(Guid LegalEntityId, int Year, int Month) : IQuery<IReadOnlyList<ProvisionRowDto>>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

internal sealed class GetProvisionsHandler(IReadStore db) : IRequestHandler<GetProvisionsQuery, IReadOnlyList<ProvisionRowDto>>
{
    public async Task<IReadOnlyList<ProvisionRowDto>> Handle(GetProvisionsQuery q, CancellationToken ct) => await Rows(db, q.LegalEntityId, q.Year, q.Month, ct);

    internal static async Task<IReadOnlyList<ProvisionRowDto>> Rows(IReadStore db, Guid legalEntityId, int year, int month, CancellationToken ct)
    {
        var entries = await db.Query<ProvisionEntry>().Where(p => p.LegalEntityId == legalEntityId && p.Year == year && p.Month == month).ToListAsync(ct);
        var ids = entries.Select(e => e.EmployeeId).Distinct().ToList();
        var people = await db.Query<Employee>().Where(e => ids.Contains(e.Id)).Select(e => new { e.Id, e.EmployeeNumber, e.DisplayName }).ToDictionaryAsync(e => e.Id, ct);
        var departments = await db.Query<Department>().ToDictionaryAsync(d => d.Id, d => d.Code, ct);
        return entries.GroupBy(e => e.EmployeeId).Select(g =>
        {
            var gr = g.FirstOrDefault(x => x.Kind == ProvisionKind.Gratuity);
            var lv = g.FirstOrDefault(x => x.Kind == ProvisionKind.Leave);
            var p = people.GetValueOrDefault(g.Key);
            var any = g.First();
            return new ProvisionRowDto(g.Key, p?.EmployeeNumber ?? "", p?.DisplayName ?? "", departments.GetValueOrDefault(any.DepartmentId), any.Currency,
                gr?.Closing ?? 0, gr?.Movement ?? 0, lv?.Closing ?? 0, lv?.Movement ?? 0, gr?.Basis, lv?.Basis);
        }).OrderBy(r => r.EmployeeNumber).ToList();
    }
}

/// <summary>The month's provisions as a spreadsheet, or (journal) as GL lines: movements debited to expense and credited to the liability per department.</summary>
[RequirePermission(Permissions.Payroll.Export), RequireModule(Modules.Payroll)]
public sealed record ExportProvisionsQuery(Guid LegalEntityId, int Year, int Month, bool Journal = false, string GratuityExpenseAccount = "6150",
    string GratuityLiabilityAccount = "2350", string LeaveExpenseAccount = "6160", string LeaveLiabilityAccount = "2360") : IQuery<FileDto>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

internal sealed class ExportProvisionsHandler(IReadStore db, ISpreadsheetService sheets) : IRequestHandler<ExportProvisionsQuery, FileDto>
{
    public async Task<FileDto> Handle(ExportProvisionsQuery q, CancellationToken ct)
    {
        var le = await db.Query<LegalEntity>().FirstAsync(l => l.Id == q.LegalEntityId, ct);
        var period = $"{q.Year}-{q.Month:00}";
        if (!q.Journal)
        {
            var rows = await GetProvisionsHandler.Rows(db, q.LegalEntityId, q.Year, q.Month, ct);
            var bytes = sheets.Export("Provisions", ["Employee number", "Employee", "Department", "Currency", "Gratuity liability", "Gratuity movement", "Leave liability", "Leave movement", "Gratuity basis", "Leave basis"],
                rows.Select(r => (IReadOnlyList<object?>)[r.EmployeeNumber, r.EmployeeName, r.Department, r.Currency, r.GratuityClosing, r.GratuityMovement, r.LeaveClosing, r.LeaveMovement, r.GratuityBasis, r.LeaveBasis]),
                $"Provisions {le.Code} {period}");
            return new FileDto(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"provisions-{le.Code}-{period}.xlsx");
        }
        var entries = await db.Query<ProvisionEntry>().Where(p => p.LegalEntityId == q.LegalEntityId && p.Year == q.Year && p.Month == q.Month && p.Movement != 0).ToListAsync(ct);
        var departments = await db.Query<Department>().ToDictionaryAsync(d => d.Id, d => d.Code, ct);
        var costCenters = await db.Query<CostCenter>().ToDictionaryAsync(c => c.Id, c => c.Code, ct);
        var lines = new List<IReadOnlyList<object?>>();
        foreach (var g in entries.GroupBy(e => (e.Kind, e.DepartmentId, e.CostCenterId, e.Currency)).OrderBy(g => g.Key.Kind).ThenBy(g => departments.GetValueOrDefault(g.Key.DepartmentId)))
        {
            var amount = g.Sum(e => e.Movement);
            if (amount == 0) continue;
            var (expense, liability, label) = g.Key.Kind == ProvisionKind.Gratuity
                ? (q.GratuityExpenseAccount, q.GratuityLiabilityAccount, "Gratuity provision")
                : (q.LeaveExpenseAccount, q.LeaveLiabilityAccount, "Leave provision");
            var dept = departments.GetValueOrDefault(g.Key.DepartmentId);
            var cc = g.Key.CostCenterId is { } c ? costCenters.GetValueOrDefault(c) : null;
            // A release (negative movement) reverses the sides.
            var (dr, cr) = amount > 0 ? (expense, liability) : (liability, expense);
            var abs = Math.Abs(amount);
            var reference = $"PROV-{le.Code}-{q.Year}{q.Month:00}";
            lines.Add([dr, dept, cc, $"{label} {period}", abs, 0m, g.Key.Currency, reference]);
            lines.Add([cr, dept, cc, $"{label} {period}", 0m, abs, g.Key.Currency, reference]);
        }
        return new FileDto(sheets.ExportCsv(["Account", "Department", "Cost centre", "Description", "Debit", "Credit", "Currency", "Reference"], lines), "text/csv",
            $"provisions-journal-{le.Code}-{period}.csv");
    }
}
