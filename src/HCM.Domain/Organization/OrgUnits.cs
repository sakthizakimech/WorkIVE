using HCM.Domain.Common;

namespace HCM.Domain.Organization;

public sealed class LegalEntity : TenantEntity, IAggregateRoot
{
    private LegalEntity() { }

    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public string CountryCode { get; private set; } = default!;
    public string BaseCurrency { get; private set; } = default!;
    public string? RegistrationNumber { get; private set; }
    public string? TaxNumber { get; private set; }
    public Address? Address { get; private set; }
    public string TimeZone { get; private set; } = "UTC";
    /// <summary>Employer identifier used by bank/WPS files (e.g., MOL establishment id in UAE).</summary>
    public string? EmployerBankId { get; private set; }
    public string? PayerBankRoutingCode { get; private set; }
    public string? PayerIban { get; private set; }
    /// <summary>Parent company in the group structure (holding → regional company → subsidiary).</summary>
    public Guid? ParentId { get; private set; }
    public bool IsActive { get; private set; } = true;

    public void SetParent(Guid? parentId)
    {
        Rule.Ensure(parentId != Id, "hierarchy_cycle", "A company cannot be its own parent.");
        ParentId = parentId;
    }

    public static LegalEntity Create(Guid tenantId, string code, string name, string countryCode, string currency, string timeZone,
        string? registrationNumber = null, string? taxNumber = null, Address? address = null) =>
        new()
        {
            TenantId = tenantId,
            Code = Guard.NotEmpty(code, nameof(code), 30).ToUpperInvariant(),
            Name = Guard.NotEmpty(name, nameof(name), 200),
            CountryCode = Guard.NotEmpty(countryCode, nameof(countryCode), 2).ToUpperInvariant(),
            BaseCurrency = currency.ToUpperInvariant(),
            TimeZone = timeZone,
            RegistrationNumber = registrationNumber,
            TaxNumber = taxNumber,
            Address = address
        };

    public void Update(string name, string? registrationNumber, string? taxNumber, Address? address, string timeZone, bool isActive)
    {
        Name = Guard.NotEmpty(name, nameof(name), 200);
        RegistrationNumber = registrationNumber;
        TaxNumber = taxNumber;
        Address = address;
        TimeZone = timeZone;
        IsActive = isActive;
    }

    public void SetBankDetails(string? employerBankId, string? routingCode, string? iban)
    {
        EmployerBankId = employerBankId;
        PayerBankRoutingCode = routingCode;
        PayerIban = iban;
    }
}

public sealed class Branch : TenantEntity, IAggregateRoot
{
    private Branch() { }

    public Guid LegalEntityId { get; private set; }
    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public Address? Address { get; private set; }
    public string TimeZone { get; private set; } = "UTC";
    public Geofence? Geofence { get; private set; }
    public Guid? HolidayCalendarId { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static Branch Create(Guid tenantId, Guid legalEntityId, string code, string name, string timeZone,
        Address? address = null, Geofence? geofence = null, Guid? holidayCalendarId = null) =>
        new()
        {
            TenantId = tenantId,
            LegalEntityId = legalEntityId,
            Code = Guard.NotEmpty(code, nameof(code), 30).ToUpperInvariant(),
            Name = Guard.NotEmpty(name, nameof(name), 200),
            TimeZone = timeZone,
            Address = address,
            Geofence = geofence,
            HolidayCalendarId = holidayCalendarId
        };

    public void Update(string name, string timeZone, Address? address, Geofence? geofence, Guid? holidayCalendarId, bool isActive)
    {
        Name = Guard.NotEmpty(name, nameof(name), 200);
        TimeZone = timeZone;
        Address = address;
        Geofence = geofence;
        HolidayCalendarId = holidayCalendarId;
        IsActive = isActive;
    }
}

public sealed class Department : TenantEntity, IAggregateRoot
{
    private Department() { }

    public Guid LegalEntityId { get; private set; }
    public Guid? BranchId { get; private set; }
    public Guid? ParentId { get; private set; }
    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public Guid? HeadEmployeeId { get; private set; }
    public Guid? CostCenterId { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static Department Create(Guid tenantId, Guid legalEntityId, string code, string name, Guid? parentId = null,
        Guid? branchId = null, Guid? costCenterId = null) =>
        new()
        {
            TenantId = tenantId,
            LegalEntityId = legalEntityId,
            Code = Guard.NotEmpty(code, nameof(code), 30).ToUpperInvariant(),
            Name = Guard.NotEmpty(name, nameof(name), 200),
            ParentId = parentId,
            BranchId = branchId,
            CostCenterId = costCenterId
        };

    public void Update(string name, Guid? parentId, Guid? branchId, Guid? costCenterId, Guid? headEmployeeId, bool isActive)
    {
        Rule.Ensure(parentId != Id, "self_parent", "A department cannot be its own parent.");
        Name = Guard.NotEmpty(name, nameof(name), 200);
        ParentId = parentId;
        BranchId = branchId;
        CostCenterId = costCenterId;
        HeadEmployeeId = headEmployeeId;
        IsActive = isActive;
    }

    public void AssignHead(Guid? employeeId) => HeadEmployeeId = employeeId;
}

public sealed class Team : TenantEntity, IAggregateRoot
{
    private Team() { }
    public Guid DepartmentId { get; private set; }
    public string Name { get; private set; } = default!;
    public Guid? LeadEmployeeId { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static Team Create(Guid tenantId, Guid departmentId, string name, Guid? leadEmployeeId = null) =>
        new() { TenantId = tenantId, DepartmentId = departmentId, Name = Guard.NotEmpty(name, nameof(name), 200), LeadEmployeeId = leadEmployeeId };

    public void Update(string name, Guid? leadEmployeeId, bool isActive)
    {
        Name = Guard.NotEmpty(name, nameof(name), 200);
        LeadEmployeeId = leadEmployeeId;
        IsActive = isActive;
    }
}

public sealed class CostCenter : TenantEntity, IAggregateRoot
{
    private CostCenter() { }
    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public Guid? LegalEntityId { get; private set; }
    public string? GlAccount { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static CostCenter Create(Guid tenantId, string code, string name, Guid? legalEntityId = null, string? glAccount = null) =>
        new() { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 30).ToUpperInvariant(), Name = Guard.NotEmpty(name, nameof(name)), LegalEntityId = legalEntityId, GlAccount = glAccount };

    public void Update(string name, string? glAccount, bool isActive)
    {
        Name = Guard.NotEmpty(name, nameof(name));
        GlAccount = glAccount;
        IsActive = isActive;
    }
}

public sealed class Grade : TenantEntity, IAggregateRoot
{
    private Grade() { }
    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public int Level { get; private set; }
    public decimal? MinSalary { get; private set; }
    public decimal? MaxSalary { get; private set; }
    public string? Currency { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static Grade Create(Guid tenantId, string code, string name, int level, decimal? min = null, decimal? max = null, string? currency = null)
    {
        Rule.Ensure(min is null || max is null || min <= max, "invalid_band", "Minimum salary must not exceed maximum salary.");
        return new Grade { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 30).ToUpperInvariant(), Name = Guard.NotEmpty(name, nameof(name)), Level = level, MinSalary = min, MaxSalary = max, Currency = currency };
    }

    public void Update(string name, int level, decimal? min, decimal? max, string? currency, bool isActive)
    {
        Rule.Ensure(min is null || max is null || min <= max, "invalid_band", "Minimum salary must not exceed maximum salary.");
        Name = Guard.NotEmpty(name, nameof(name));
        Level = level;
        MinSalary = min;
        MaxSalary = max;
        Currency = currency;
        IsActive = isActive;
    }

    public bool IsWithinBand(decimal salary) => (MinSalary is null || salary >= MinSalary) && (MaxSalary is null || salary <= MaxSalary);
}

public sealed class Position : TenantEntity, IAggregateRoot
{
    private Position() { }
    public string Code { get; private set; } = default!;
    public LocalizedText Title { get; private set; } = new();
    public Guid DepartmentId { get; private set; }
    public Guid? GradeId { get; private set; }
    public Guid? ReportsToPositionId { get; private set; }
    public int Headcount { get; private set; } = 1;
    public bool IsActive { get; private set; } = true;

    public static Position Create(Guid tenantId, string code, LocalizedText title, Guid departmentId, Guid? gradeId = null,
        Guid? reportsTo = null, int headcount = 1) =>
        new() { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 30).ToUpperInvariant(), Title = title, DepartmentId = departmentId, GradeId = gradeId, ReportsToPositionId = reportsTo, Headcount = Guard.Positive(headcount, nameof(headcount)) };

    public void Update(LocalizedText title, Guid departmentId, Guid? gradeId, Guid? reportsTo, int headcount, bool isActive)
    {
        Rule.Ensure(reportsTo != Id, "self_report", "A position cannot report to itself.");
        Title = title;
        DepartmentId = departmentId;
        GradeId = gradeId;
        ReportsToPositionId = reportsTo;
        Headcount = Guard.Positive(headcount, nameof(headcount));
        IsActive = isActive;
    }
}
