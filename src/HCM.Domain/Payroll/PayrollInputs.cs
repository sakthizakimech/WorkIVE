using HCM.Domain.Common;
using HCM.Domain.Workflow;

namespace HCM.Domain.Payroll;

/// <summary>One-off payroll input for a period: bonus, deduction, retro pay, reimbursement.</summary>
public sealed class PayrollAdjustment : TenantEntity, IAggregateRoot
{
    private PayrollAdjustment() { }
    public Guid EmployeeId { get; private set; }
    public int Year { get; private set; }
    public int Month { get; private set; }
    public string ComponentCode { get; private set; } = default!;
    public decimal Amount { get; private set; }
    public bool IsRetro { get; private set; }
    public DateOnly? RetroFrom { get; private set; }
    public DateOnly? RetroTo { get; private set; }
    public string Reason { get; private set; } = default!;
    public Guid? ProcessedInRunId { get; private set; }
    /// <summary>Only this company's run picks the adjustment up (e.g. a settlement by the old company in a transfer month); null for any.</summary>
    public Guid? LegalEntityId { get; private set; }

    public PayrollAdjustment ForCompany(Guid legalEntityId) { LegalEntityId = legalEntityId; return this; }

    public static PayrollAdjustment Create(Guid tenantId, Guid employeeId, int year, int month, string componentCode, decimal amount, string reason,
        bool isRetro = false, DateOnly? retroFrom = null, DateOnly? retroTo = null)
    {
        Rule.Ensure(amount != 0, "zero_amount", "Adjustment amount cannot be zero.");
        Rule.Ensure(!isRetro || (retroFrom is not null && retroTo is not null && retroTo >= retroFrom), "retro_period", "Retro adjustments need a valid period.");
        return new PayrollAdjustment
        {
            TenantId = tenantId, EmployeeId = employeeId, Year = year, Month = month, ComponentCode = componentCode.ToUpperInvariant(),
            Amount = amount, Reason = Guard.NotEmpty(reason, nameof(reason), 500), IsRetro = isRetro, RetroFrom = retroFrom, RetroTo = retroTo
        };
    }

    public void MarkProcessed(Guid runId) => ProcessedInRunId = runId;
    public void Unprocess() => ProcessedInRunId = null;
}

public enum LoanStatus { Requested = 0, Active = 1, Closed = 2, Rejected = 3, Cancelled = 4 }

public sealed class LoanRepayment : TenantEntity
{
    private LoanRepayment() { }
    internal LoanRepayment(Guid tenantId, int year, int month, decimal amount, Guid? runId) { TenantId = tenantId; Year = year; Month = month; Amount = amount; PayrollRunId = runId; }
    public Guid LoanId { get; private set; }
    public int Year { get; private set; }
    public int Month { get; private set; }
    public decimal Amount { get; private set; }
    public Guid? PayrollRunId { get; private set; }
}

/// <summary>Loan or salary advance recovered through payroll installments.</summary>
public sealed class Loan : TenantEntity, IAggregateRoot, IWorkflowSubject
{
    private readonly List<LoanRepayment> _repayments = [];
    private Loan() { }

    public Guid EmployeeId { get; private set; }
    public string LoanType { get; private set; } = default!;
    public decimal Principal { get; private set; }
    public string Currency { get; private set; } = default!;
    public int Installments { get; private set; }
    public decimal InstallmentAmount { get; private set; }
    public int StartYear { get; private set; }
    public int StartMonth { get; private set; }
    public LoanStatus LoanStatus { get; private set; }
    public WorkflowStatus Status { get; private set; }
    public Guid? WorkflowInstanceId { get; private set; }
    public string? Reason { get; private set; }
    public IReadOnlyCollection<LoanRepayment> Repayments => _repayments.AsReadOnly();

    public decimal Repaid => _repayments.Sum(r => r.Amount);
    public decimal Outstanding => Principal - Repaid;
    public string SubjectType => WorkflowSubjectTypes.Loan;

    public static Loan Request(Guid tenantId, Guid employeeId, string loanType, decimal principal, string currency, int installments, int startYear, int startMonth, string? reason)
    {
        Rule.Ensure(principal > 0, "invalid_principal", "Loan amount must be positive.");
        Guard.Positive(installments, nameof(installments));
        return new Loan
        {
            TenantId = tenantId, EmployeeId = employeeId, LoanType = Guard.NotEmpty(loanType, nameof(loanType), 50), Principal = principal,
            Currency = currency.ToUpperInvariant(), Installments = installments,
            InstallmentAmount = Math.Round(principal / installments, 2, MidpointRounding.AwayFromZero),
            StartYear = startYear, StartMonth = startMonth, LoanStatus = LoanStatus.Requested, Status = WorkflowStatus.Submitted, Reason = reason
        };
    }

    /// <summary>Installment due for a period (last installment absorbs rounding difference).</summary>
    public decimal InstallmentDue(int year, int month)
    {
        if (LoanStatus != LoanStatus.Active) return 0;
        if (year * 12 + month < StartYear * 12 + StartMonth) return 0;
        if (_repayments.Any(r => r.Year == year && r.Month == month)) return 0;
        return Math.Min(InstallmentAmount, Outstanding);
    }

    public void RecordRepayment(int year, int month, decimal amount, Guid? runId)
    {
        Rule.Ensure(LoanStatus == LoanStatus.Active, "loan_inactive", "Loan is not active.");
        Rule.Ensure(amount > 0 && amount <= Outstanding, "invalid_repayment", "Repayment exceeds outstanding balance.");
        Rule.Ensure(!_repayments.Any(r => r.Year == year && r.Month == month && r.PayrollRunId == runId && runId != null), "duplicate_repayment", "Installment already recorded for this run.");
        _repayments.Add(new LoanRepayment(TenantId, year, month, amount, runId));
        if (Outstanding <= 0) LoanStatus = LoanStatus.Closed;
    }

    public void ReverseRepaymentsForRun(Guid runId)
    {
        _repayments.RemoveAll(r => r.PayrollRunId == runId);
        if (Outstanding > 0 && LoanStatus == LoanStatus.Closed) LoanStatus = LoanStatus.Active;
    }

    public IReadOnlyDictionary<string, object?> GetWorkflowContext() => new Dictionary<string, object?>
    {
        ["amount"] = Principal, ["installments"] = Installments, ["loanType"] = LoanType
    };

    public void OnWorkflowStarted(Guid instanceId) { WorkflowInstanceId = instanceId; Status = WorkflowStatus.InProgress; }
    public void OnWorkflowApproved() { Status = WorkflowStatus.Approved; LoanStatus = LoanStatus.Active; }
    public void OnWorkflowRejected() { Status = WorkflowStatus.Rejected; LoanStatus = LoanStatus.Rejected; }
    public void OnWorkflowReturned() => Status = WorkflowStatus.Returned;
    public void OnWorkflowCancelled() { Status = WorkflowStatus.Cancelled; LoanStatus = LoanStatus.Cancelled; }
}
