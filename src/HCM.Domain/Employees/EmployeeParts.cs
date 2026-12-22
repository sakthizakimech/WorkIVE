using HCM.Domain.Common;

namespace HCM.Domain.Employees;

public sealed record PersonName(string FirstName, string? MiddleName, string LastName, string? NativeFullName)
{
    public string FullName => string.Join(' ', new[] { FirstName, MiddleName, LastName }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

public sealed class Dependent : TenantEntity
{
    private Dependent() { }
    internal Dependent(Guid tenantId, string name, DependentRelation relation, DateOnly? dob, Gender gender, string? nationality, bool insured)
    {
        TenantId = tenantId;
        Name = Guard.NotEmpty(name, nameof(name), 200);
        Relation = relation;
        DateOfBirth = dob;
        Gender = gender;
        Nationality = nationality;
        IsInsured = insured;
    }
    public Guid EmployeeId { get; private set; }
    public string Name { get; private set; } = default!;
    public DependentRelation Relation { get; private set; }
    public DateOnly? DateOfBirth { get; private set; }
    public Gender Gender { get; private set; }
    public string? Nationality { get; private set; }
    public bool IsInsured { get; private set; }
}

/// <summary>Identity or work document (passport, visa, Emirates ID, PAN, Aadhaar, ...) with expiry tracking.</summary>
public sealed class EmployeeDocument : TenantEntity
{
    private EmployeeDocument() { }
    internal EmployeeDocument(Guid tenantId, string documentType, string number, string? issuingCountry, DateOnly? issueDate, DateOnly? expiryDate, Guid? fileId)
    {
        Rule.Ensure(issueDate is null || expiryDate is null || expiryDate > issueDate, "invalid_expiry", "Expiry date must be after issue date.");
        TenantId = tenantId;
        DocumentType = Guard.NotEmpty(documentType, nameof(documentType), 50);
        Number = Guard.NotEmpty(number, nameof(number), 100);
        IssuingCountry = issuingCountry;
        IssueDate = issueDate;
        ExpiryDate = expiryDate;
        FileId = fileId;
    }
    public Guid EmployeeId { get; private set; }
    public string DocumentType { get; private set; } = default!;
    public string Number { get; private set; } = default!;
    public string? IssuingCountry { get; private set; }
    public DateOnly? IssueDate { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }
    public Guid? FileId { get; private set; }
    public DateOnly? LastExpiryAlertOn { get; private set; }

    public bool IsExpired(DateOnly today) => ExpiryDate is not null && ExpiryDate < today;
    public bool ExpiresWithin(DateOnly today, int days) => ExpiryDate is not null && ExpiryDate >= today && ExpiryDate <= today.AddDays(days);
    public void MarkAlerted(DateOnly on) => LastExpiryAlertOn = on;

    internal void Renew(string number, DateOnly? issueDate, DateOnly? expiryDate, Guid? fileId)
    {
        Number = Guard.NotEmpty(number, nameof(number), 100);
        IssueDate = issueDate;
        ExpiryDate = expiryDate;
        FileId = fileId ?? FileId;
        LastExpiryAlertOn = null;
    }
}

public sealed class BankAccount : TenantEntity
{
    private BankAccount() { }
    internal BankAccount(Guid tenantId, string bankName, string accountName, string accountNumber, string? iban, string? routingCode, string? swift, string currency)
    {
        TenantId = tenantId;
        BankName = Guard.NotEmpty(bankName, nameof(bankName), 200);
        AccountName = Guard.NotEmpty(accountName, nameof(accountName), 200);
        AccountNumber = Guard.NotEmpty(accountNumber, nameof(accountNumber), 64);
        Iban = iban;
        RoutingCode = routingCode;
        SwiftCode = swift;
        Currency = currency.ToUpperInvariant();
    }
    public Guid EmployeeId { get; private set; }
    public string BankName { get; private set; } = default!;
    public string AccountName { get; private set; } = default!;
    /// <summary>Encrypted at rest by the persistence layer.</summary>
    public string AccountNumber { get; private set; } = default!;
    public string? Iban { get; private set; }
    /// <summary>IFSC (India), bank routing / agent code (UAE WPS), etc.</summary>
    public string? RoutingCode { get; private set; }
    public string? SwiftCode { get; private set; }
    public string Currency { get; private set; } = default!;
    public bool IsPrimary { get; internal set; }
    public decimal? SplitPercentage { get; internal set; }

    /// <summary>Corrects the account number (already encrypted) and routing code, e.g. after a bank-file validation failure.</summary>
    public void CorrectDetails(string accountNumber, string? routingCode)
    {
        AccountNumber = Guard.NotEmpty(accountNumber, nameof(accountNumber), 64);
        RoutingCode = routingCode;
    }
}

public sealed class EmploymentContract : TenantEntity, IEffectiveDated
{
    private EmploymentContract() { }
    internal EmploymentContract(Guid tenantId, string number, ContractType type, EmploymentType employmentType, DateOnly from, DateOnly? to,
        int noticePeriodDays, int probationMonths, decimal weeklyHours, Guid? documentFileId)
    {
        Rule.Ensure(to is null || to >= from, "invalid_contract_dates", "Contract end must be after start.");
        TenantId = tenantId;
        ContractNumber = number;
        ContractType = type;
        EmploymentType = employmentType;
        EffectiveFrom = from;
        EffectiveTo = to;
        NoticePeriodDays = noticePeriodDays;
        ProbationMonths = probationMonths;
        WeeklyHours = weeklyHours;
        DocumentFileId = documentFileId;
    }
    public Guid EmployeeId { get; private set; }
    public string ContractNumber { get; private set; } = default!;
    public ContractType ContractType { get; private set; }
    public EmploymentType EmploymentType { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public int NoticePeriodDays { get; private set; }
    public int ProbationMonths { get; private set; }
    public decimal WeeklyHours { get; private set; }
    public Guid? DocumentFileId { get; private set; }

    internal void Close(DateOnly endDate) => EffectiveTo = endDate < EffectiveFrom ? EffectiveFrom : endDate;
}

/// <summary>Effective-dated job assignment: where and in what role the employee works.</summary>
public sealed class JobAssignment : TenantEntity, IEffectiveDated
{
    private JobAssignment() { }
    internal JobAssignment(Guid tenantId, JobDetails details, DateOnly from, JobChangeReason reason, string? notes)
    {
        TenantId = tenantId;
        LegalEntityId = details.LegalEntityId;
        BranchId = details.BranchId;
        DepartmentId = details.DepartmentId;
        TeamId = details.TeamId;
        PositionId = details.PositionId;
        GradeId = details.GradeId;
        ManagerId = details.ManagerId;
        CostCenterId = details.CostCenterId;
        JobTitle = details.JobTitle;
        FunctionalManagerId = details.FunctionalManagerId;
        DimensionValues = details.Dimensions?.Values.ToList() ?? [];
        EffectiveFrom = from;
        Reason = reason;
        Notes = notes;
    }
    public Guid EmployeeId { get; private set; }
    public Guid LegalEntityId { get; private set; }
    public Guid? BranchId { get; private set; }
    public Guid DepartmentId { get; private set; }
    public Guid? TeamId { get; private set; }
    public Guid? PositionId { get; private set; }
    public Guid? GradeId { get; private set; }
    public Guid? ManagerId { get; private set; }
    public Guid? CostCenterId { get; private set; }
    public string JobTitle { get; private set; } = default!;
    public Guid? FunctionalManagerId { get; private set; }
    /// <summary>Dimension values held during this assignment (for reporting as at a date).</summary>
    public List<Guid> DimensionValues { get; private set; } = [];

    internal void SetDimensionValues(IEnumerable<Guid> values) => DimensionValues = values.ToList();
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public JobChangeReason Reason { get; private set; }
    public string? Notes { get; private set; }

    internal void Close(DateOnly lastDay) => EffectiveTo = lastDay;
}

public sealed record JobDetails(
    Guid LegalEntityId, Guid? BranchId, Guid DepartmentId, Guid? TeamId, Guid? PositionId, Guid? GradeId,
    Guid? ManagerId, Guid? CostCenterId, string JobTitle,
    Guid? FunctionalManagerId = null,
    /// <summary>One value per dimension, keyed by dimension. Null keeps the current values.</summary>
    IReadOnlyDictionary<Guid, Guid>? Dimensions = null);

/// <summary>The employee's current value of a dimension (mirrors the current job record, for filtering and access).</summary>
public sealed class EmployeeDimensionValue : TenantEntity
{
    private EmployeeDimensionValue() { }
    internal EmployeeDimensionValue(Guid tenantId, Guid dimensionId, Guid valueId) { TenantId = tenantId; DimensionId = dimensionId; DimensionValueId = valueId; }
    public Guid EmployeeId { get; private set; }
    public Guid DimensionId { get; private set; }
    public Guid DimensionValueId { get; private set; }
    internal void Change(Guid valueId) => DimensionValueId = valueId;
}

public sealed class SalaryComponentAmount : TenantEntity
{
    private SalaryComponentAmount() { }
    internal SalaryComponentAmount(Guid tenantId, string componentCode, decimal amount)
    {
        TenantId = tenantId;
        ComponentCode = Guard.NotEmpty(componentCode, nameof(componentCode), 50).ToUpperInvariant();
        Amount = Guard.NotNegative(amount, nameof(amount));
    }
    public Guid SalaryRecordId { get; private set; }
    public string ComponentCode { get; private set; } = default!;
    public decimal Amount { get; private set; }
}

/// <summary>Effective-dated salary package (monthly component amounts).</summary>
public sealed class SalaryRecord : TenantEntity, IEffectiveDated
{
    private readonly List<SalaryComponentAmount> _components = [];
    private SalaryRecord() { }
    internal SalaryRecord(Guid tenantId, string currency, DateOnly from, SalaryChangeReason reason, IEnumerable<(string Code, decimal Amount)> components, Guid? structureId, string? notes)
    {
        TenantId = tenantId;
        Currency = currency.ToUpperInvariant();
        EffectiveFrom = from;
        Reason = reason;
        SalaryStructureId = structureId;
        Notes = notes;
        foreach (var (code, amount) in components) _components.Add(new SalaryComponentAmount(tenantId, code, amount));
        Rule.Ensure(_components.Count > 0, "salary_empty", "Salary must contain at least one component.");
        Rule.Ensure(_components.Select(c => c.ComponentCode).Distinct().Count() == _components.Count, "duplicate_component", "Salary components must be unique.");
    }
    public Guid EmployeeId { get; private set; }
    public string Currency { get; private set; } = default!;
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public SalaryChangeReason Reason { get; private set; }
    public Guid? SalaryStructureId { get; private set; }
    public string? Notes { get; private set; }
    public IReadOnlyCollection<SalaryComponentAmount> Components => _components.AsReadOnly();

    public decimal MonthlyGross => _components.Sum(c => c.Amount);
    public decimal AmountOf(string code) => _components.FirstOrDefault(c => c.ComponentCode.Equals(code, StringComparison.OrdinalIgnoreCase))?.Amount ?? 0m;

    internal void Close(DateOnly lastDay) => EffectiveTo = lastDay;
}

public sealed class ChecklistItem : TenantEntity
{
    private ChecklistItem() { }
    internal ChecklistItem(Guid tenantId, ChecklistKind kind, string title, string? ownerRole, DateOnly? dueDate, bool isBlocking, int order)
    {
        TenantId = tenantId;
        Kind = kind;
        Title = Guard.NotEmpty(title, nameof(title), 300);
        OwnerRole = ownerRole;
        DueDate = dueDate;
        IsBlocking = isBlocking;
        Order = order;
    }
    public Guid EmployeeId { get; private set; }
    public ChecklistKind Kind { get; private set; }
    public string Title { get; private set; } = default!;
    public string? OwnerRole { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public bool IsBlocking { get; private set; }
    public int Order { get; private set; }
    public bool IsCompleted { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public string? CompletedBy { get; private set; }

    internal void Complete(string by, DateTime at)
    {
        IsCompleted = true;
        CompletedAt = at;
        CompletedBy = by;
    }

    internal void Reopen()
    {
        IsCompleted = false;
        CompletedAt = null;
        CompletedBy = null;
    }
}
