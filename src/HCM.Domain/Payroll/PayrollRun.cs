using HCM.Domain.Common;
using HCM.Domain.Workflow;

namespace HCM.Domain.Payroll;

public enum PayrollRunStatus { Draft = 0, Calculated = 1, InReview = 2, Approved = 3, Locked = 4, Published = 5, Cancelled = 6 }
public enum PayrollRunType { Regular = 0, OffCycle = 1, FinalSettlement = 2, Bonus = 3 }

public sealed class PayslipLine : TenantEntity
{
    private PayslipLine() { }
    internal PayslipLine(Guid tenantId, string code, string name, PayComponentType type, decimal amount, bool isTaxable, int order, string? glAccount, string? note)
    {
        TenantId = tenantId; ComponentCode = code; ComponentName = name; Type = type; Amount = amount; IsTaxable = isTaxable; Order = order; GlAccount = glAccount; Note = note;
    }
    public Guid PayslipId { get; private set; }
    public string ComponentCode { get; private set; } = default!;
    public string ComponentName { get; private set; } = default!;
    public PayComponentType Type { get; private set; }
    public decimal Amount { get; private set; }
    public bool IsTaxable { get; private set; }
    public int Order { get; private set; }
    public string? GlAccount { get; private set; }
    public string? Note { get; private set; }
}

public sealed record PayslipLineInput(string Code, string Name, PayComponentType Type, decimal Amount, bool IsTaxable, int Order, string? GlAccount, string? Note = null);

public sealed record PayslipInput(
    Guid EmployeeId, string EmployeeNumber, string EmployeeName, Guid? DepartmentId, Guid? CostCenterId, string Currency,
    decimal WorkingDays, decimal PaidDays, decimal LopDays, decimal OvertimeHours, string? BankName, string? BankAccount, string? Iban,
    string? RoutingCode, IReadOnlyList<PayslipLineInput> Lines, string? Warnings, IReadOnlyList<Guid>? DimensionValues = null, IReadOnlyList<CostSplit>? Allocation = null);

public sealed class Payslip : TenantEntity
{
    private readonly List<PayslipLine> _lines = [];
    private Payslip() { }

    internal Payslip(Guid tenantId, PayslipInput input)
    {
        TenantId = tenantId;
        EmployeeId = input.EmployeeId;
        EmployeeNumber = input.EmployeeNumber;
        EmployeeName = input.EmployeeName;
        DepartmentId = input.DepartmentId;
        CostCenterId = input.CostCenterId;
        Currency = input.Currency;
        WorkingDays = input.WorkingDays;
        PaidDays = input.PaidDays;
        LopDays = input.LopDays;
        OvertimeHours = input.OvertimeHours;
        BankName = input.BankName;
        BankAccount = input.BankAccount;
        Iban = input.Iban;
        RoutingCode = input.RoutingCode;
        Warnings = input.Warnings;
        DimensionValues = input.DimensionValues?.ToList() ?? [];
        Allocation = input.Allocation?.ToList() ?? [];
        foreach (var l in input.Lines.Where(l => l.Amount != 0))
            _lines.Add(new PayslipLine(tenantId, l.Code, l.Name, l.Type, l.Amount, l.IsTaxable, l.Order, l.GlAccount, l.Note));
        GrossEarnings = _lines.Where(l => l.Type == PayComponentType.Earning).Sum(l => l.Amount);
        TotalDeductions = _lines.Where(l => l.Type == PayComponentType.Deduction).Sum(l => l.Amount);
        EmployerContributions = _lines.Where(l => l.Type == PayComponentType.EmployerContribution).Sum(l => l.Amount);
        NetPay = GrossEarnings - TotalDeductions;
    }

    public Guid PayrollRunId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public string EmployeeNumber { get; private set; } = default!;
    public string EmployeeName { get; private set; } = default!;
    public Guid? DepartmentId { get; private set; }
    public Guid? CostCenterId { get; private set; }
    public string Currency { get; private set; } = default!;
    public decimal WorkingDays { get; private set; }
    public decimal PaidDays { get; private set; }
    public decimal LopDays { get; private set; }
    public decimal OvertimeHours { get; private set; }
    public decimal GrossEarnings { get; private set; }
    public decimal TotalDeductions { get; private set; }
    public decimal EmployerContributions { get; private set; }
    public decimal NetPay { get; private set; }
    public string? BankName { get; private set; }
    public string? BankAccount { get; private set; }
    public string? Iban { get; private set; }
    public string? RoutingCode { get; private set; }
    public string? Warnings { get; private set; }
    public bool IsOnHold { get; private set; }
    /// <summary>The employee's dimension values when the payslip was calculated.</summary>
    public List<Guid> DimensionValues { get; private set; } = [];
    /// <summary>The cost split in force for the period; empty = everything to <see cref="CostCenterId"/>.</summary>
    public List<CostSplit> Allocation { get; private set; } = [];
    public Guid? PdfFileId { get; private set; }
    public IReadOnlyCollection<PayslipLine> Lines => _lines.OrderBy(l => l.Type).ThenBy(l => l.Order).ToList().AsReadOnly();

    internal void Hold(bool hold) => IsOnHold = hold;
    public void AttachPdf(Guid fileId) => PdfFileId = fileId;
    /// <summary>GDPR erasure: keeps amounts for statutory retention, removes identity and bank details.</summary>
    public void Anonymize(string placeholderName) { EmployeeName = placeholderName; BankName = null; BankAccount = null; Iban = null; RoutingCode = null; PdfFileId = null; }
}

/// <summary>Payroll run for one legal entity and period. Lifecycle: Draft → Calculated → InReview → Approved → Locked → Published.</summary>
public sealed class PayrollRun : TenantEntity, IAggregateRoot, IWorkflowSubject
{
    private readonly List<Payslip> _payslips = [];
    private PayrollRun() { }

    public Guid LegalEntityId { get; private set; }
    public int Year { get; private set; }
    public int Month { get; private set; }
    public PayrollRunType RunType { get; private set; }
    public DateOnly PeriodStart { get; private set; }
    public DateOnly PeriodEnd { get; private set; }
    public DateOnly PayDate { get; private set; }
    public string Currency { get; private set; } = default!;
    public PayrollRunStatus RunStatus { get; private set; }
    public WorkflowStatus Status { get; private set; }
    public Guid? WorkflowInstanceId { get; private set; }
    public DateTime? CalculatedAt { get; private set; }
    public DateTime? ApprovedAt { get; private set; }
    public DateTime? LockedAt { get; private set; }
    public DateTime? PublishedAt { get; private set; }
    public int EmployeeCount { get; private set; }
    public decimal TotalGross { get; private set; }
    public decimal TotalDeductions { get; private set; }
    public decimal TotalNet { get; private set; }
    public decimal TotalEmployerCost { get; private set; }
    public string? Notes { get; private set; }
    public IReadOnlyCollection<Payslip> Payslips => _payslips.AsReadOnly();

    public string SubjectType => WorkflowSubjectTypes.PayrollRun;
    public bool IsEditable => RunStatus is PayrollRunStatus.Draft or PayrollRunStatus.Calculated;

    public static PayrollRun Create(Guid tenantId, Guid legalEntityId, int year, int month, string currency, DateOnly payDate,
        PayrollRunType type = PayrollRunType.Regular, DateOnly? periodStart = null, DateOnly? periodEnd = null)
    {
        Rule.Ensure(month is >= 1 and <= 12, "invalid_month", "Month must be between 1 and 12.");
        var start = periodStart ?? new DateOnly(year, month, 1);
        var end = periodEnd ?? start.AddMonths(1).AddDays(-1);
        Rule.Ensure(end >= start, "invalid_period", "Period end must be after start.");
        return new PayrollRun
        {
            TenantId = tenantId, LegalEntityId = legalEntityId, Year = year, Month = month, Currency = currency.ToUpperInvariant(),
            PeriodStart = start, PeriodEnd = end, PayDate = payDate, RunType = type, RunStatus = PayrollRunStatus.Draft, Status = WorkflowStatus.Draft
        };
    }

    public void SetResults(IEnumerable<PayslipInput> payslips, DateTime now)
    {
        Rule.Ensure(IsEditable, "run_not_editable", $"Payroll run is {RunStatus} and cannot be recalculated.");
        _payslips.Clear();
        foreach (var p in payslips) _payslips.Add(new Payslip(TenantId, p));
        Rule.Ensure(_payslips.Select(p => p.EmployeeId).Distinct().Count() == _payslips.Count, "duplicate_employee", "An employee appears twice in the run.");
        RecalculateTotals();
        RunStatus = PayrollRunStatus.Calculated;
        CalculatedAt = now;
        Raise(new PayrollRunCalculated(TenantId, Id, EmployeeCount, TotalNet));
    }

    public void HoldPayslip(Guid employeeId, bool hold)
    {
        Rule.Ensure(RunStatus is PayrollRunStatus.Calculated or PayrollRunStatus.InReview, "run_not_reviewable", "Payslips can only be held during review.");
        (_payslips.FirstOrDefault(p => p.EmployeeId == employeeId) ?? throw new NotFoundException("Payslip", employeeId)).Hold(hold);
        RecalculateTotals();
    }

    private void RecalculateTotals()
    {
        var active = _payslips.Where(p => !p.IsOnHold).ToList();
        EmployeeCount = active.Count;
        TotalGross = active.Sum(p => p.GrossEarnings);
        TotalDeductions = active.Sum(p => p.TotalDeductions);
        TotalNet = active.Sum(p => p.NetPay);
        TotalEmployerCost = TotalGross + active.Sum(p => p.EmployerContributions);
    }

    public void SubmitForReview(string? notes)
    {
        Rule.Ensure(RunStatus == PayrollRunStatus.Calculated, "not_calculated", "Calculate the payroll before submitting for review.");
        Rule.Ensure(_payslips.Count > 0, "empty_run", "Payroll run has no payslips.");
        RunStatus = PayrollRunStatus.InReview;
        Status = WorkflowStatus.Submitted;
        Notes = notes;
    }

    public IReadOnlyDictionary<string, object?> GetWorkflowContext() => new Dictionary<string, object?>
    {
        ["totalNet"] = TotalNet, ["employeeCount"] = EmployeeCount, ["legalEntityId"] = LegalEntityId.ToString(), ["currency"] = Currency
    };

    public void OnWorkflowStarted(Guid instanceId) { WorkflowInstanceId = instanceId; Status = WorkflowStatus.InProgress; }

    public void OnWorkflowApproved()
    {
        Status = WorkflowStatus.Approved;
        RunStatus = PayrollRunStatus.Approved;
        ApprovedAt = DateTime.UtcNow;
        Raise(new PayrollRunApproved(TenantId, Id));
    }

    public void OnWorkflowRejected() { Status = WorkflowStatus.Rejected; RunStatus = PayrollRunStatus.Calculated; }
    public void OnWorkflowReturned() { Status = WorkflowStatus.Returned; RunStatus = PayrollRunStatus.Calculated; }
    public void OnWorkflowCancelled() { Status = WorkflowStatus.Cancelled; RunStatus = PayrollRunStatus.Calculated; }

    public void Lock(DateTime now)
    {
        Rule.Ensure(RunStatus == PayrollRunStatus.Approved, "not_approved", "Only approved payroll can be locked.");
        RunStatus = PayrollRunStatus.Locked;
        LockedAt = now;
        Raise(new PayrollRunLocked(TenantId, Id, LegalEntityId, PeriodStart, PeriodEnd));
    }

    public void Publish(DateTime now)
    {
        Rule.Ensure(RunStatus == PayrollRunStatus.Locked, "not_locked", "Lock the payroll before publishing payslips.");
        RunStatus = PayrollRunStatus.Published;
        PublishedAt = now;
        Raise(new PayrollRunPublished(TenantId, Id, _payslips.Where(p => !p.IsOnHold).Select(p => p.EmployeeId).ToList(), Year, Month));
    }

    /// <summary>Reopens an approved (not yet locked) run for corrections.</summary>
    public void Reopen()
    {
        Rule.Ensure(RunStatus is PayrollRunStatus.Approved or PayrollRunStatus.InReview, "cannot_reopen", "Locked or published payroll cannot be reopened.");
        RunStatus = PayrollRunStatus.Calculated;
        Status = WorkflowStatus.Draft;
        WorkflowInstanceId = null;
    }

    public void Cancel()
    {
        Rule.Ensure(IsEditable, "cannot_cancel", "Only draft or calculated payroll can be cancelled.");
        RunStatus = PayrollRunStatus.Cancelled;
    }
}

public sealed record PayrollRunCalculated(Guid TenantId, Guid RunId, int EmployeeCount, decimal TotalNet) : DomainEvent;
public sealed record PayrollRunApproved(Guid TenantId, Guid RunId) : DomainEvent;
public sealed record PayrollRunLocked(Guid TenantId, Guid RunId, Guid LegalEntityId, DateOnly PeriodStart, DateOnly PeriodEnd) : DomainEvent, IIntegrationEvent;
public sealed record PayrollRunPublished(Guid TenantId, Guid RunId, IReadOnlyList<Guid> EmployeeIds, int Year, int Month) : DomainEvent, IIntegrationEvent;
