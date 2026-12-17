using FluentValidation;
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

namespace HCM.Application.Features.Payroll;

// ======================= Cost allocation =======================
public sealed record CostAllocationDto(Guid Id, DateOnly EffectiveFrom, DateOnly? EffectiveTo, IReadOnlyList<CostSplit> Splits, string? Note);

[RequirePermission(Permissions.Payroll.View, Permissions.Employees.View), RequireModule(Modules.Payroll)]
public sealed record ListCostAllocationsQuery(Guid EmployeeId) : IQuery<IReadOnlyList<CostAllocationDto>>;

internal sealed class ListCostAllocationsHandler(IReadStore db, IAccessService access) : IRequestHandler<ListCostAllocationsQuery, IReadOnlyList<CostAllocationDto>>
{
    public async Task<IReadOnlyList<CostAllocationDto>> Handle(ListCostAllocationsQuery q, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(q.EmployeeId, Permissions.Employees.View, ct);
        return (await db.Query<CostAllocation>().Where(a => a.EmployeeId == q.EmployeeId).OrderByDescending(a => a.EffectiveFrom).ToListAsync(ct))
            .Select(a => new CostAllocationDto(a.Id, a.EffectiveFrom, a.EffectiveTo, a.Splits, a.Note)).ToList();
    }
}

/// <summary>Splits the employee's cost from a date; the allocation in force until then ends the day before. An empty split list returns to the employee's own cost centre.</summary>
[RequirePermission(Permissions.Payroll.StructureManage), RequireModule(Modules.Payroll)]
public sealed record SetCostAllocationCommand(Guid EmployeeId, DateOnly EffectiveFrom, IReadOnlyList<CostSplit> Splits, string? Note) : ICommand<Guid?>;

public sealed class SetCostAllocationValidator : AbstractValidator<SetCostAllocationCommand>
{
    public SetCostAllocationValidator() => RuleFor(x => x.Note).MaximumLength(500);
}

internal sealed class SetCostAllocationHandler(IRepository<CostAllocation> repo, IReadStore db, IAccessService access, ITenantContext tenant)
    : IRequestHandler<SetCostAllocationCommand, Guid?>
{
    public async Task<Guid?> Handle(SetCostAllocationCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Payroll.StructureManage, ct);
        var employee = await db.Query<Employee>().Where(e => e.Id == c.EmployeeId).Select(e => new { e.LegalEntityId }).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Employee", c.EmployeeId);
        if (c.Splits.Count > 0)
        {
            CostAllocation.Validate(c.Splits);
            var centres = c.Splits.Where(s => s.CostCenterId is not null).Select(s => s.CostCenterId!.Value).Distinct().ToList();
            var valid = await db.Query<CostCenter>().CountAsync(cc => centres.Contains(cc.Id) && cc.IsActive && (cc.LegalEntityId == null || cc.LegalEntityId == employee.LegalEntityId), ct);
            if (valid != centres.Count) throw new DomainException("Choose active cost centres of the employee's legal entity.", "invalid_cost_center");
            var values = c.Splits.SelectMany(s => s.DimensionValues ?? []).Distinct().ToList();
            if (values.Count > 0 && await db.Query<DimensionValue>().CountAsync(v => values.Contains(v.Id) && v.IsActive, ct) != values.Count)
                throw new DomainException("Choose active dimension values.", "invalid_dimension_value");
        }

        var existing = await repo.ListAsync(new AdHocSpecification<CostAllocation>(a => a.EmployeeId == c.EmployeeId && (a.EffectiveTo == null || a.EffectiveTo >= c.EffectiveFrom)), ct);
        foreach (var a in existing)
        {
            if (a.EffectiveFrom >= c.EffectiveFrom) repo.Remove(a); // replaced from the same or an earlier date
            else a.End(c.EffectiveFrom.AddDays(-1));
        }
        if (c.Splits.Count == 0) return null;
        var allocation = CostAllocation.Create(tenant.RequireTenantId(), c.EmployeeId, c.EffectiveFrom, c.Splits, c.Note);
        await repo.AddAsync(allocation, ct);
        return allocation.Id;
    }
}

// ======================= GL account mapping =======================
public sealed record GlAccountMappingDto(Guid Id, Guid? LegalEntityId, string? LegalEntityName, string? ComponentCode, GlAccountKind Kind, string Account);

[RequirePermission(Permissions.Payroll.ComponentManage, Permissions.Payroll.Export), RequireModule(Modules.Payroll)]
public sealed record ListGlAccountMappingsQuery : IQuery<IReadOnlyList<GlAccountMappingDto>>;

internal sealed class ListGlAccountMappingsHandler(IReadStore db) : IRequestHandler<ListGlAccountMappingsQuery, IReadOnlyList<GlAccountMappingDto>>
{
    public async Task<IReadOnlyList<GlAccountMappingDto>> Handle(ListGlAccountMappingsQuery q, CancellationToken ct)
    {
        var names = await db.Query<LegalEntity>().ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        return (await db.Query<GlAccountMapping>().ToListAsync(ct))
            .OrderBy(m => m.LegalEntityId is null ? "" : names.GetValueOrDefault(m.LegalEntityId.Value)).ThenBy(m => m.Kind).ThenBy(m => m.ComponentCode)
            .Select(m => new GlAccountMappingDto(m.Id, m.LegalEntityId, m.LegalEntityId is null ? null : names.GetValueOrDefault(m.LegalEntityId.Value), m.ComponentCode, m.Kind, m.Account))
            .ToList();
    }
}

[RequirePermission(Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll)]
public sealed record SaveGlAccountMappingCommand(Guid? Id, Guid? LegalEntityId, string? ComponentCode, GlAccountKind Kind, string Account) : ICommand<Guid>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

public sealed class SaveGlAccountMappingValidator : AbstractValidator<SaveGlAccountMappingCommand>
{
    public SaveGlAccountMappingValidator()
    {
        RuleFor(x => x.Account).NotEmpty().MaximumLength(50);
        RuleFor(x => x.ComponentCode).Empty().When(x => x.Kind == GlAccountKind.NetPayable).WithMessage("Net pay is not per component.");
    }
}

internal sealed class SaveGlAccountMappingHandler(IRepository<GlAccountMapping> repo, IReadStore db, ITenantContext tenant) : IRequestHandler<SaveGlAccountMappingCommand, Guid>
{
    public async Task<Guid> Handle(SaveGlAccountMappingCommand c, CancellationToken ct)
    {
        var code = string.IsNullOrWhiteSpace(c.ComponentCode) ? null : c.ComponentCode.Trim().ToUpperInvariant();
        if (code is not null && !await db.Query<PayComponent>().AnyAsync(p => p.Code == code, ct)) throw new NotFoundException("PayComponent", code);
        var same = await repo.FirstOrDefaultAsync(new AdHocSpecification<GlAccountMapping>(m => m.LegalEntityId == c.LegalEntityId && m.ComponentCode == code && m.Kind == c.Kind), ct);
        if (same is not null && same.Id != c.Id) throw new ConflictException("A mapping for this entity, component and kind already exists.");
        if (c.Id is { } id)
        {
            var m = await repo.GetRequiredAsync(id, ct);
            m.ChangeAccount(c.Account);
            return m.Id;
        }
        var mapping = GlAccountMapping.Create(tenant.RequireTenantId(), c.LegalEntityId, code, c.Kind, c.Account);
        await repo.AddAsync(mapping, ct);
        return mapping.Id;
    }
}

[RequirePermission(Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll)]
public sealed record DeleteGlAccountMappingCommand(Guid Id) : ICommand;

internal sealed class DeleteGlAccountMappingHandler(IRepository<GlAccountMapping> repo, IAccessService access) : IRequestHandler<DeleteGlAccountMappingCommand>
{
    public async Task Handle(DeleteGlAccountMappingCommand c, CancellationToken ct)
    {
        var m = await repo.GetRequiredAsync(c.Id, ct);
        await access.EnsureLegalEntityAsync(m.LegalEntityId, [Permissions.Payroll.ComponentManage], ct);
        repo.Remove(m);
    }
}

// ======================= Journal =======================
/// <summary>
/// GL journal of a run: expenses debited per account, department, cost centre and journal dimensions (split by each employee's cost allocation),
/// deductions and employer contributions credited to liability accounts, net pay to salaries payable. Accounts come from the GL mappings
/// (entity + component, component, entity, company), then the component's own account, then the defaults given here.
/// </summary>
[RequirePermission(Permissions.Payroll.Export), RequireModule(Modules.Payroll)]
public sealed record ExportPayrollJournalQuery(Guid RunId, string SalaryPayableAccount = "2100", string DefaultExpenseAccount = "6000", string DefaultLiabilityAccount = "2200")
    : IQuery<FileDto>, IPayrollRunRequest;

internal sealed class ExportPayrollJournalHandler(IReadStore db, ISpreadsheetService sheets) : IRequestHandler<ExportPayrollJournalQuery, FileDto>
{
    private sealed record Key(string Account, string? Department, string? CostCenter, string Dimensions, string Description);

    public async Task<FileDto> Handle(ExportPayrollJournalQuery q, CancellationToken ct)
    {
        var run = await db.Query<PayrollRun>().FirstOrDefaultAsync(r => r.Id == q.RunId, ct) ?? throw new NotFoundException("PayrollRun", q.RunId);
        var entity = await db.Query<LegalEntity>().FirstAsync(l => l.Id == run.LegalEntityId, ct);
        var slips = await db.Query<Payslip>().Include(p => p.Lines).Where(p => p.PayrollRunId == run.Id && !p.IsOnHold).ToListAsync(ct);
        var costCenters = await db.Query<CostCenter>().ToDictionaryAsync(c => c.Id, c => c.Code, ct);
        var departments = await db.Query<Department>().ToDictionaryAsync(d => d.Id, d => d.Code, ct);
        var dimensions = await db.Query<Dimension>().Where(d => d.IsActive && d.InJournal).OrderBy(d => d.Order).ThenBy(d => d.Code).ToListAsync(ct);
        var dimensionIds = dimensions.Select(d => d.Id).ToList();
        var values = await db.Query<DimensionValue>().Where(v => dimensionIds.Contains(v.DimensionId)).ToDictionaryAsync(v => v.Id, ct);
        var mappings = await db.Query<GlAccountMapping>().ToListAsync(ct);

        string Account(GlAccountKind kind, string? component, string? componentAccount, string fallback)
        {
            var best = mappings.Select(m => (m, Rank: m.Match(run.LegalEntityId, component, kind))).Where(x => x.Rank >= 0).OrderByDescending(x => x.Rank).ToList();
            // Mappings naming the component (with or without the entity) beat the component's own account, which beats entity/company defaults.
            if (best.FirstOrDefault(x => x.Rank >= 2) is { m: not null } specific) return specific.m.Account;
            if (!string.IsNullOrWhiteSpace(componentAccount) && kind != GlAccountKind.EmployerLiability) return componentAccount;
            return best.FirstOrDefault().m?.Account ?? fallback;
        }

        // Dimension codes in journal column order; split values override the employee's own for their dimension.
        string DimensionCodes(IEnumerable<Guid> employeeValues, IEnumerable<Guid>? overrides)
        {
            var byDimension = new Dictionary<Guid, DimensionValue>();
            foreach (var id in employeeValues.Concat(overrides ?? []))
                if (values.TryGetValue(id, out var v)) byDimension[v.DimensionId] = v;
            return string.Join("|", dimensions.Select(d => byDimension.TryGetValue(d.Id, out var v) ? v.ExternalCode ?? v.Code : ""));
        }

        var totals = new Dictionary<Key, (decimal Debit, decimal Credit)>();
        void Post(Key key, decimal debit, decimal credit)
        {
            var (d, c) = totals.GetValueOrDefault(key);
            totals[key] = (d + debit, c + credit);
        }

        foreach (var slip in slips)
        {
            var splits = slip.Allocation.Count > 0 ? slip.Allocation : [new CostSplit(slip.CostCenterId, 100m)];
            var department = slip.DepartmentId is { } dep ? departments.GetValueOrDefault(dep) : null;
            foreach (var line in slip.Lines)
            {
                switch (line.Type)
                {
                    case PayComponentType.Earning or PayComponentType.EmployerContribution:
                    {
                        var account = Account(GlAccountKind.Expense, line.ComponentCode, line.GlAccount, q.DefaultExpenseAccount);
                        var parts = CostAllocation.Divide(line.Amount, splits);
                        for (var i = 0; i < splits.Count; i++)
                        {
                            var cc = splits[i].CostCenterId is { } id ? costCenters.GetValueOrDefault(id) : null;
                            Post(new Key(account, department, cc, DimensionCodes(slip.DimensionValues, splits[i].DimensionValues), line.ComponentCode), parts[i], 0);
                        }
                        if (line.Type == PayComponentType.EmployerContribution)
                            Post(new Key(Account(GlAccountKind.EmployerLiability, line.ComponentCode, null, q.DefaultLiabilityAccount), null, null, "", $"{line.ComponentCode} payable"), 0, line.Amount);
                        break;
                    }
                    case PayComponentType.Deduction:
                        Post(new Key(Account(GlAccountKind.Deduction, line.ComponentCode, line.GlAccount, q.DefaultLiabilityAccount), null, null, "", line.ComponentCode), 0, line.Amount);
                        break;
                }
            }
        }
        Post(new Key(Account(GlAccountKind.NetPayable, null, null, q.SalaryPayableAccount), null, null, "", "Net salaries payable"), 0, slips.Sum(s => s.NetPay));

        var entries = totals.Select(t => (t.Key, Debit: Math.Round(t.Value.Debit, 2), Credit: Math.Round(t.Value.Credit, 2)))
            .Select(t => t.Debit > 0 && t.Credit > 0 ? (t.Key, Debit: Math.Max(0, t.Debit - t.Credit), Credit: Math.Max(0, t.Credit - t.Debit)) : t)
            .Where(t => t.Debit != 0 || t.Credit != 0)
            .OrderBy(t => t.Debit == 0).ThenBy(t => t.Key.Account).ThenBy(t => t.Key.Department).ThenBy(t => t.Key.CostCenter).ThenBy(t => t.Key.Dimensions).ToList();
        var difference = entries.Sum(e => e.Debit) - entries.Sum(e => e.Credit);
        if (Math.Abs(difference) >= 0.01m)
            entries.Add((new Key(q.SalaryPayableAccount, null, null, "", "Rounding"), difference < 0 ? -difference : 0, difference > 0 ? difference : 0));

        var headers = new[] { "Date", "Legal entity", "Account", "Department", "Cost center" }
            .Concat(dimensions.Select(d => d.Code)).Concat(["Description", "Debit", "Credit", "Currency", "Reference"]).ToArray();
        var rows = entries.Select(e =>
        {
            var dims = e.Key.Dimensions.Length == 0 ? new string[dimensions.Count] : e.Key.Dimensions.Split('|');
            return (IReadOnlyList<object?>)new object?[] { run.PayDate.ToString("yyyy-MM-dd"), entity.Code, e.Key.Account, e.Key.Department, e.Key.CostCenter }
                .Concat(dims.Select(d => string.IsNullOrEmpty(d) ? null : (object?)d))
                .Concat([e.Key.Description, e.Debit, e.Credit, run.Currency, $"PR-{entity.Code}-{run.Year}{run.Month:00}"]).ToList();
        }).ToList();
        return new FileDto(sheets.ExportCsv(headers, rows), "text/csv", $"payroll-journal-{entity.Code}-{run.Year}-{run.Month:00}.csv");
    }
}
