using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Rules;
using HCM.Application.Common.Security;
using HCM.Application.Features.Workflow;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using HCM.Domain.Workflow;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Payroll;

// ---------- Pay components ----------

public sealed record PayComponentDto(Guid Id, string Code, LocalizedText Name, PayComponentType Type, CalculationMethod Method, string? Formula, string? BaseComponentCode,
    decimal? Percentage, bool IsTaxable, bool IsRecurring, bool IsProrated, bool CountsForGratuity, bool CountsForSocialSecurity, bool ShowOnPayslip, int PayslipOrder,
    int CalculationOrder, RoundingRule Rounding, int RoundingDecimals, string? GlAccount, string? CountryCode, bool IsSystem, bool IsActive);

[RequirePermission(Permissions.Payroll.View, Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll)]
public sealed record ListPayComponentsQuery(bool IncludeInactive = false) : IQuery<IReadOnlyList<PayComponentDto>>;

internal sealed class ListPayComponentsHandler(IReadStore db) : IRequestHandler<ListPayComponentsQuery, IReadOnlyList<PayComponentDto>>
{
    public async Task<IReadOnlyList<PayComponentDto>> Handle(ListPayComponentsQuery q, CancellationToken ct)
    {
        var list = db.Query<PayComponent>();
        if (!q.IncludeInactive) list = list.Where(c => c.IsActive);
        return (await list.OrderBy(c => c.CalculationOrder).ThenBy(c => c.Code).ToListAsync(ct)).Select(ToDto).ToList();
    }

    internal static PayComponentDto ToDto(PayComponent c) => new(c.Id, c.Code, c.Name, c.Type, c.Method, c.Formula, c.BaseComponentCode, c.Percentage, c.IsTaxable, c.IsRecurring,
        c.IsProrated, c.CountsForGratuity, c.CountsForSocialSecurity, c.ShowOnPayslip, c.PayslipOrder, c.CalculationOrder, c.Rounding, c.RoundingDecimals, c.GlAccount, c.CountryCode,
        c.IsSystem, c.IsActive);
}

[RequirePermission(Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll), TenantWide]
public sealed record SavePayComponentCommand(Guid? Id, string Code, LocalizedText Name, PayComponentType Type, CalculationMethod Method, string? Formula, string? BaseComponentCode,
    decimal? Percentage, bool IsTaxable, bool IsRecurring, bool IsProrated, bool CountsForGratuity, bool CountsForSocialSecurity, bool ShowOnPayslip, int PayslipOrder,
    int CalculationOrder, RoundingRule Rounding, int RoundingDecimals, string? GlAccount, string? CountryCode, bool IsActive) : ICommand<Guid>;

public sealed class SavePayComponentValidator : AbstractValidator<SavePayComponentCommand>
{
    public SavePayComponentValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30).Matches("^[A-Za-z0-9_]+$");
        RuleFor(x => x.Name).Must(n => n.Values.Any(v => !string.IsNullOrWhiteSpace(v))).WithMessage("Name is required.");
        RuleFor(x => x.Formula).NotEmpty().When(x => x.Method == CalculationMethod.Formula);
        RuleFor(x => x.Formula).Must(f => ExpressionEvaluator.Validate(f!) is null).When(x => !string.IsNullOrWhiteSpace(x.Formula)).WithMessage(x => ExpressionEvaluator.Validate(x.Formula!) ?? "");
        RuleFor(x => x.BaseComponentCode).NotEmpty().When(x => x.Method == CalculationMethod.PercentOfComponent);
        RuleFor(x => x.Percentage).NotNull().InclusiveBetween(0, 1000).When(x => x.Method == CalculationMethod.PercentOfComponent);
        RuleFor(x => x.RoundingDecimals).InclusiveBetween(0, 4);
    }
}

internal sealed class SavePayComponentHandler(IRepository<PayComponent> repo, IReadStore db, ITenantContext tenant) : IRequestHandler<SavePayComponentCommand, Guid>
{
    public async Task<Guid> Handle(SavePayComponentCommand c, CancellationToken ct)
    {
        var code = c.Code.ToUpperInvariant();
        if (await db.Query<PayComponent>().AnyAsync(x => x.Code == code && x.Id != c.Id && x.CountryCode == c.CountryCode, ct))
            throw new ConflictException($"Component {code} already exists.");
        if (c.BaseComponentCode is not null && !await db.Query<PayComponent>().AnyAsync(x => x.Code == c.BaseComponentCode.ToUpper(), ct))
            throw new DomainException($"Base component {c.BaseComponentCode} does not exist.", "base_missing");
        PayComponent comp;
        if (c.Id is null)
        {
            comp = PayComponent.Create(tenant.RequireTenantId(), code, c.Name, c.Type, c.Method, c.Formula, c.BaseComponentCode, c.Percentage, c.CalculationOrder, c.PayslipOrder);
            await repo.AddAsync(comp, ct);
        }
        else
        {
            comp = await repo.GetRequiredAsync(c.Id.Value, ct);
            comp.UpdateCalculation(c.Name, c.Method, c.Formula, c.BaseComponentCode, c.Percentage, c.CalculationOrder, c.PayslipOrder, c.IsActive);
        }
        comp.Configure(c.IsTaxable, c.IsRecurring, c.IsProrated, c.CountsForGratuity, c.CountsForSocialSecurity, c.ShowOnPayslip, c.Rounding, c.RoundingDecimals, c.GlAccount, c.CountryCode);
        return comp.Id;
    }
}

[RequirePermission(Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll), TenantWide]
public sealed record DeletePayComponentCommand(Guid Id) : ICommand;

internal sealed class DeletePayComponentHandler(IRepository<PayComponent> repo, IReadStore db) : IRequestHandler<DeletePayComponentCommand>
{
    public async Task Handle(DeletePayComponentCommand c, CancellationToken ct)
    {
        var comp = await repo.GetRequiredAsync(c.Id, ct);
        if (comp.IsSystem) throw new ForbiddenException("System components cannot be deleted; deactivate them instead.");
        if (await db.Query<SalaryComponentAmount>().AnyAsync(a => a.ComponentCode == comp.Code, ct))
            throw new ConflictException("Component is used in employee salaries; deactivate it instead.");
        repo.Remove(comp);
    }
}

/// <summary>Formula sandbox for the component designer: validates and evaluates against sample variables.</summary>
[RequirePermission(Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll)]
public sealed record TestFormulaQuery(string Formula, Dictionary<string, decimal> Variables) : IQuery<FormulaTestResult>;
public sealed record FormulaTestResult(bool IsValid, decimal? Result, string? Error);

internal sealed class TestFormulaHandler(IExpressionEvaluator evaluator) : IRequestHandler<TestFormulaQuery, FormulaTestResult>
{
    public Task<FormulaTestResult> Handle(TestFormulaQuery q, CancellationToken ct)
    {
        if (ExpressionEvaluator.Validate(q.Formula) is { } error) return Task.FromResult(new FormulaTestResult(false, null, error));
        try
        {
            var vars = q.Variables.ToDictionary(k => k.Key, v => (object?)v.Value, StringComparer.OrdinalIgnoreCase);
            return Task.FromResult(new FormulaTestResult(true, evaluator.EvaluateDecimal(q.Formula, vars), null));
        }
        catch (DomainException ex) { return Task.FromResult(new FormulaTestResult(false, null, ex.Message)); }
    }
}

// ---------- Salary structures ----------

public sealed record SalaryStructureLineDto(string ComponentCode, decimal? DefaultAmount, string? Formula);
public sealed record SalaryStructureDto(Guid Id, string Code, string Name, Guid? LegalEntityId, Guid? GradeId, string Currency, bool IsActive, IReadOnlyList<SalaryStructureLineDto> Lines);

[RequirePermission(Permissions.Payroll.View, Permissions.Payroll.StructureManage, Permissions.Employees.SalaryEdit), RequireModule(Modules.Payroll)]
public sealed record ListSalaryStructuresQuery(Guid? LegalEntityId, Guid? GradeId) : IQuery<IReadOnlyList<SalaryStructureDto>>;

internal sealed class ListSalaryStructuresHandler(IReadStore db) : IRequestHandler<ListSalaryStructuresQuery, IReadOnlyList<SalaryStructureDto>>
{
    public async Task<IReadOnlyList<SalaryStructureDto>> Handle(ListSalaryStructuresQuery q, CancellationToken ct)
    {
        var list = db.Query<SalaryStructure>().Include(s => s.Lines).AsQueryable();
        if (q.LegalEntityId is not null) list = list.Where(s => s.LegalEntityId == null || s.LegalEntityId == q.LegalEntityId);
        if (q.GradeId is not null) list = list.Where(s => s.GradeId == null || s.GradeId == q.GradeId);
        return (await list.OrderBy(s => s.Code).ToListAsync(ct))
            .Select(s => new SalaryStructureDto(s.Id, s.Code, s.Name, s.LegalEntityId, s.GradeId, s.Currency, s.IsActive,
                s.Lines.Select(l => new SalaryStructureLineDto(l.ComponentCode, l.DefaultAmount, l.Formula)).ToList())).ToList();
    }
}

[RequirePermission(Permissions.Payroll.StructureManage), RequireModule(Modules.Payroll)]
public sealed record SaveSalaryStructureCommand(Guid? Id, string Code, string Name, Guid? LegalEntityId, Guid? GradeId, string Currency, bool IsActive,
    IReadOnlyList<SalaryStructureLineDto> Lines) : ICommand<Guid>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

public sealed class SaveSalaryStructureValidator : AbstractValidator<SaveSalaryStructureCommand>
{
    public SaveSalaryStructureValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Currency).Length(3);
        RuleFor(x => x.Lines).NotEmpty();
        RuleForEach(x => x.Lines).Must(l => l.Formula is null || ExpressionEvaluator.Validate(l.Formula) is null).WithMessage("Invalid line formula.");
    }
}

internal sealed class SaveSalaryStructureHandler(IRepository<SalaryStructure> repo, IReadStore db, ITenantContext tenant) : IRequestHandler<SaveSalaryStructureCommand, Guid>
{
    public async Task<Guid> Handle(SaveSalaryStructureCommand c, CancellationToken ct)
    {
        var codes = c.Lines.Select(l => l.ComponentCode.ToUpperInvariant()).ToList();
        var known = await db.Query<PayComponent>().Where(p => codes.Contains(p.Code)).Select(p => p.Code).ToListAsync(ct);
        var missing = codes.Except(known).ToList();
        if (missing.Count > 0) throw new DomainException($"Unknown components: {string.Join(", ", missing)}", "unknown_component");
        SalaryStructure s;
        if (c.Id is null)
        {
            if (await db.Query<SalaryStructure>().AnyAsync(x => x.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Structure {c.Code} already exists.");
            s = SalaryStructure.Create(tenant.RequireTenantId(), c.Code, c.Name, c.Currency, c.LegalEntityId, c.GradeId);
            await repo.AddAsync(s, ct);
        }
        else
        {
            s = await repo.FirstOrDefaultAsync(new AdHocSpecification<SalaryStructure>(x => x.Id == c.Id, false, nameof(SalaryStructure.Lines)), ct) ?? throw new NotFoundException("SalaryStructure", c.Id);
            s.Update(c.Name, c.LegalEntityId, c.GradeId, c.IsActive);
        }
        s.SetLines(c.Lines.Select(l => (l.ComponentCode, l.DefaultAmount, l.Formula)));
        return s.Id;
    }
}

/// <summary>Splits a gross/CTC amount into components using a structure (salary-change wizard).</summary>
[RequirePermission(Permissions.Payroll.StructureManage, Permissions.Employees.SalaryEdit), RequireModule(Modules.Payroll)]
public sealed record PreviewSalaryStructureQuery(Guid StructureId, decimal Gross) : IQuery<IReadOnlyList<SalaryComponentPreview>>;
public sealed record SalaryComponentPreview(string ComponentCode, string Name, PayComponentType Type, decimal Amount);

internal sealed class PreviewSalaryStructureHandler(IReadStore db, IExpressionEvaluator evaluator) : IRequestHandler<PreviewSalaryStructureQuery, IReadOnlyList<SalaryComponentPreview>>
{
    public async Task<IReadOnlyList<SalaryComponentPreview>> Handle(PreviewSalaryStructureQuery q, CancellationToken ct)
    {
        var s = await db.Query<SalaryStructure>().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == q.StructureId, ct) ?? throw new NotFoundException("SalaryStructure", q.StructureId);
        var comps = await db.Query<PayComponent>().ToDictionaryAsync(c => c.Code, ct);
        var vars = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["GROSS"] = q.Gross, ["CTC"] = q.Gross };
        var result = new List<SalaryComponentPreview>();
        var allocated = 0m;
        foreach (var line in s.Lines.OrderBy(l => comps.GetValueOrDefault(l.ComponentCode)?.CalculationOrder ?? 999))
        {
            var amount = line.Formula is not null ? evaluator.EvaluateDecimal(line.Formula, vars) : line.DefaultAmount ?? 0;
            if (line.Formula?.Contains("REMAINDER", StringComparison.OrdinalIgnoreCase) == true) { vars["REMAINDER"] = q.Gross - allocated; amount = evaluator.EvaluateDecimal(line.Formula, vars); }
            amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
            vars[line.ComponentCode] = amount;
            var comp = comps.GetValueOrDefault(line.ComponentCode);
            if ((comp?.Type ?? PayComponentType.Earning) == PayComponentType.Earning) allocated += amount;
            vars["REMAINDER"] = q.Gross - allocated;
            result.Add(new SalaryComponentPreview(line.ComponentCode, comp?.Name.Resolve("en") ?? line.ComponentCode, comp?.Type ?? PayComponentType.Earning, amount));
        }
        return result;
    }
}

// ---------- Adjustments ----------

public sealed record PayrollAdjustmentDto(Guid Id, Guid EmployeeId, string EmployeeName, int Year, int Month, string ComponentCode, decimal Amount, string Reason, bool IsRetro,
    DateOnly? RetroFrom, DateOnly? RetroTo, Guid? ProcessedInRunId);

[RequirePermission(Permissions.Payroll.AdjustmentManage, Permissions.Payroll.View), RequireModule(Modules.Payroll)]
public sealed record ListPayrollAdjustmentsQuery(int? Year = null, int? Month = null, Guid? EmployeeId = null) : IQuery<IReadOnlyList<PayrollAdjustmentDto>>;

internal sealed class ListPayrollAdjustmentsHandler(IReadStore db, IAccessService access, IClock clock) : IRequestHandler<ListPayrollAdjustmentsQuery, IReadOnlyList<PayrollAdjustmentDto>>
{
    public async Task<IReadOnlyList<PayrollAdjustmentDto>> Handle(ListPayrollAdjustmentsQuery q, CancellationToken ct)
    {
        // Defaults to the current payroll month.
        q = q with { Year = q.Year ?? clock.UtcNow.Year, Month = q.Month ?? clock.UtcNow.Month };
        var scoped = await access.ScopedEmployeeIdsAsync(Permissions.Payroll.View, ct);
        var query = from a in db.Query<PayrollAdjustment>()
                    join e in db.Query<Employee>() on a.EmployeeId equals e.Id
                    where a.Year == q.Year && a.Month == q.Month && scoped.Contains(a.EmployeeId)
                    select new { a, e.DisplayName };
        if (q.EmployeeId is not null) query = query.Where(x => x.a.EmployeeId == q.EmployeeId);
        return await query.OrderBy(x => x.DisplayName).Select(x => new PayrollAdjustmentDto(x.a.Id, x.a.EmployeeId, x.DisplayName, x.a.Year, x.a.Month, x.a.ComponentCode, x.a.Amount,
            x.a.Reason, x.a.IsRetro, x.a.RetroFrom, x.a.RetroTo, x.a.ProcessedInRunId)).ToListAsync(ct);
    }
}

[RequirePermission(Permissions.Payroll.AdjustmentManage), RequireModule(Modules.Payroll)]
/// <param name="Months">Repeat the adjustment in this many consecutive months from Year/Month (e.g. a deduction recovered over six months).</param>
public sealed record CreatePayrollAdjustmentCommand(Guid EmployeeId, int Year, int Month, string ComponentCode, decimal Amount, string Reason, bool IsRetro, DateOnly? RetroFrom, DateOnly? RetroTo,
    int Months = 1) : ICommand<Guid>;

public sealed class CreatePayrollAdjustmentValidator : AbstractValidator<CreatePayrollAdjustmentCommand>
{
    public CreatePayrollAdjustmentValidator()
    {
        RuleFor(x => x.Month).InclusiveBetween(1, 12);
        RuleFor(x => x.Amount).NotEqual(0);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(480);
        RuleFor(x => x.ComponentCode).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Months).InclusiveBetween(1, 60);
        RuleFor(x => x.Months).Equal(1).When(x => x.IsRetro).WithMessage("A retro adjustment is for one month.");
    }
}

internal sealed class CreatePayrollAdjustmentHandler(IRepository<PayrollAdjustment> repo, IReadStore db, IAccessService access, ITenantContext tenant)
    : IRequestHandler<CreatePayrollAdjustmentCommand, Guid>
{
    public async Task<Guid> Handle(CreatePayrollAdjustmentCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Payroll.AdjustmentManage, ct);
        Guid first = default;
        for (var i = 0; i < c.Months; i++)
        {
            var at = new DateOnly(c.Year, c.Month, 1).AddMonths(i);
            await EnsurePeriodOpenAsync(db, c.EmployeeId, at.Year, at.Month, ct);
            var reason = c.Months > 1 ? $"{c.Reason} ({i + 1}/{c.Months})" : c.Reason;
            var a = PayrollAdjustment.Create(tenant.RequireTenantId(), c.EmployeeId, at.Year, at.Month, c.ComponentCode, c.Amount, reason, c.IsRetro, c.RetroFrom, c.RetroTo);
            await repo.AddAsync(a, ct);
            if (i == 0) first = a.Id;
        }
        return first;
    }

    internal static async Task EnsurePeriodOpenAsync(IReadStore db, Guid employeeId, int year, int month, CancellationToken ct)
    {
        var le = await db.Query<Employee>().Where(e => e.Id == employeeId).Select(e => e.LegalEntityId).FirstOrDefaultAsync(ct);
        if (await db.Query<PayrollRun>().AnyAsync(r => r.LegalEntityId == le && r.Year == year && r.Month == month && r.RunType == PayrollRunType.Regular
                && (r.RunStatus == PayrollRunStatus.Locked || r.RunStatus == PayrollRunStatus.Published), ct))
            throw new DomainException("Payroll for this period is locked; add the adjustment to the next period (as retro).", "period_locked");
    }
}

[RequirePermission(Permissions.Payroll.AdjustmentManage), RequireModule(Modules.Payroll)]
public sealed record DeletePayrollAdjustmentCommand(Guid Id) : ICommand;

internal sealed class DeletePayrollAdjustmentHandler(IRepository<PayrollAdjustment> repo) : IRequestHandler<DeletePayrollAdjustmentCommand>
{
    public async Task Handle(DeletePayrollAdjustmentCommand c, CancellationToken ct)
    {
        var a = await repo.GetRequiredAsync(c.Id, ct);
        if (a.ProcessedInRunId is not null) throw new ConflictException("Adjustment was already paid in a locked payroll.");
        repo.Remove(a);
    }
}

/// <summary>Bulk adjustments from a spreadsheet (EmployeeNumber, ComponentCode, Amount, Reason).</summary>
[RequirePermission(Permissions.Payroll.AdjustmentManage), RequireModule(Modules.Payroll)]
public sealed record ImportPayrollAdjustmentsCommand(int Year, int Month, string FileName, byte[] Content) : ICommand<ImportResultDto>;
public sealed record ImportResultDto(int Imported, IReadOnlyList<string> Errors);

internal sealed class ImportPayrollAdjustmentsHandler(IRepository<PayrollAdjustment> repo, IReadStore db, ISpreadsheetService sheets, IAccessService access, ITenantContext tenant)
    : IRequestHandler<ImportPayrollAdjustmentsCommand, ImportResultDto>
{
    public async Task<ImportResultDto> Handle(ImportPayrollAdjustmentsCommand c, CancellationToken ct)
    {
        using var stream = new MemoryStream(c.Content);
        var rows = sheets.Read(stream, c.FileName);
        var numbers = rows.Select(r => r.GetValueOrDefault("EmployeeNumber")).Where(n => n is not null).Distinct().ToList();
        var scoped = await access.ScopedEmployeeIdsAsync(Permissions.Payroll.AdjustmentManage, ct);
        var employees = await db.Query<Employee>().Where(e => numbers.Contains(e.EmployeeNumber) && scoped.Contains(e.Id)).ToDictionaryAsync(e => e.EmployeeNumber, e => e.Id, ct);
        var codes = (await db.Query<PayComponent>().Select(p => p.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        var imported = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var line = i + 2;
            var number = r.GetValueOrDefault("EmployeeNumber");
            if (number is null || !employees.TryGetValue(number, out var empId)) { errors.Add($"Row {line}: unknown employee '{number}'."); continue; }
            var code = r.GetValueOrDefault("ComponentCode");
            if (code is null || !codes.Contains(code)) { errors.Add($"Row {line}: unknown component '{code}'."); continue; }
            if (!decimal.TryParse(r.GetValueOrDefault("Amount"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var amount) || amount == 0)
            { errors.Add($"Row {line}: invalid amount."); continue; }
            try
            {
                await CreatePayrollAdjustmentHandler.EnsurePeriodOpenAsync(db, empId, c.Year, c.Month, ct);
                await repo.AddAsync(PayrollAdjustment.Create(tenant.RequireTenantId(), empId, c.Year, c.Month, code, amount, r.GetValueOrDefault("Reason") ?? "Imported"), ct);
                imported++;
            }
            catch (DomainException ex) { errors.Add($"Row {line}: {ex.Message}"); }
        }
        return new ImportResultDto(imported, errors);
    }
}

// ---------- Loans ----------

public sealed record LoanDto(Guid Id, Guid EmployeeId, string EmployeeName, string LoanType, decimal Principal, string Currency, int Installments, decimal InstallmentAmount,
    int StartYear, int StartMonth, LoanStatus LoanStatus, WorkflowStatus ApprovalStatus, decimal Repaid, decimal Outstanding, string? Reason);

[Authenticated, RequireModule(Modules.Payroll)]
public sealed record GetMyLoansQuery : IQuery<IReadOnlyList<LoanDto>>;

internal sealed class GetMyLoansHandler(IReadStore db, ICurrentUser user) : IRequestHandler<GetMyLoansQuery, IReadOnlyList<LoanDto>>
{
    public async Task<IReadOnlyList<LoanDto>> Handle(GetMyLoansQuery q, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        return await LoanQueries.ProjectAsync(db, db.Query<Loan>().Where(l => l.EmployeeId == me), ct);
    }
}

[RequirePermission(Permissions.Payroll.LoanManage, Permissions.Payroll.View), RequireModule(Modules.Payroll)]
public sealed record ListLoansQuery(LoanStatus? Status, Guid? EmployeeId) : IQuery<IReadOnlyList<LoanDto>>;

internal sealed class ListLoansHandler(IReadStore db, IAccessService access) : IRequestHandler<ListLoansQuery, IReadOnlyList<LoanDto>>
{
    public async Task<IReadOnlyList<LoanDto>> Handle(ListLoansQuery q, CancellationToken ct)
    {
        var scoped = await access.ScopedEmployeeIdsAsync(Permissions.Payroll.View, ct);
        var loans = db.Query<Loan>().Where(l => scoped.Contains(l.EmployeeId));
        if (q.Status is not null) loans = loans.Where(l => l.LoanStatus == q.Status);
        if (q.EmployeeId is not null) loans = loans.Where(l => l.EmployeeId == q.EmployeeId);
        return await LoanQueries.ProjectAsync(db, loans, ct);
    }
}

internal static class LoanQueries
{
    public static async Task<IReadOnlyList<LoanDto>> ProjectAsync(IReadStore db, IQueryable<Loan> loans, CancellationToken ct)
    {
        var list = await loans.Include(l => l.Repayments).OrderByDescending(l => l.CreatedAt).Take(500).ToListAsync(ct);
        var ids = list.Select(l => l.EmployeeId).Distinct().ToList();
        var names = await db.Query<Employee>().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.DisplayName, ct);
        return list.Select(l => new LoanDto(l.Id, l.EmployeeId, names.GetValueOrDefault(l.EmployeeId, ""), l.LoanType, l.Principal, l.Currency, l.Installments, l.InstallmentAmount,
            l.StartYear, l.StartMonth, l.LoanStatus, l.Status, l.Repaid, l.Outstanding, l.Reason)).ToList();
    }
}

/// <summary>Loan / salary advance request. Raised by the employee (ESS) or by payroll on behalf of an employee; goes through workflow.</summary>
[Authenticated, RequireModule(Modules.Payroll)]
public sealed record RequestLoanCommand(Guid? EmployeeId, string LoanType, decimal Principal, int Installments, int StartYear, int StartMonth, string? Reason) : ICommand<Guid>;

public sealed class RequestLoanValidator : AbstractValidator<RequestLoanCommand>
{
    public RequestLoanValidator()
    {
        RuleFor(x => x.LoanType).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Principal).GreaterThan(0);
        RuleFor(x => x.Installments).InclusiveBetween(1, 120);
        RuleFor(x => x.StartMonth).InclusiveBetween(1, 12);
    }
}

internal sealed class RequestLoanHandler(IRepository<Loan> loans, IReadStore db, ICurrentUser user, IAccessService access, ITenantContext tenant, IWorkflowEngine workflow)
    : IRequestHandler<RequestLoanCommand, Guid>
{
    public async Task<Guid> Handle(RequestLoanCommand c, CancellationToken ct)
    {
        var employeeId = c.EmployeeId ?? user.RequireEmployeeId();
        if (employeeId != user.EmployeeId) await access.EnsureCanAccessEmployeeAsync(employeeId, Permissions.Payroll.LoanManage, ct);
        else await access.EnsurePermissionAsync(Permissions.Ess.RequestCreate, ct);
        var e = await db.Query<Employee>().Include(x => x.SalaryHistory).FirstOrDefaultAsync(x => x.Id == employeeId, ct) ?? throw new NotFoundException("Employee", employeeId);
        if (await db.Query<Loan>().AnyAsync(l => l.EmployeeId == employeeId && (l.LoanStatus == LoanStatus.Requested || l.LoanStatus == LoanStatus.Active) && l.LoanType == c.LoanType, ct))
            throw new ConflictException($"An open {c.LoanType} already exists.");
        var currency = e.CurrentSalary(DateOnly.FromDateTime(DateTime.UtcNow))?.Currency ?? "USD";
        var loan = Loan.Request(tenant.RequireTenantId(), employeeId, c.LoanType, c.Principal, currency, c.Installments, c.StartYear, c.StartMonth, c.Reason);
        await loans.AddAsync(loan, ct);
        await workflow.SubmitAsync(loan, $"{c.LoanType} request – {e.DisplayName}", $"{c.Principal:N2} {currency} over {c.Installments} month(s)", employeeId, ct);
        return loan.Id;
    }
}
