using HCM.Domain.Common;
using HCM.Domain.Payroll;

namespace HCM.Domain.Employees;

/// <summary>Employee aggregate: personal data, job/salary history, contracts and lifecycle.</summary>
public sealed class Employee : TenantEntity, IAggregateRoot
{
    private readonly List<Dependent> _dependents = [];
    private readonly List<EmployeeDocument> _documents = [];
    private readonly List<BankAccount> _bankAccounts = [];
    private readonly List<EmployeeDimensionValue> _dimensions = [];
    private readonly List<EmploymentContract> _contracts = [];
    private readonly List<JobAssignment> _jobHistory = [];
    private readonly List<SalaryRecord> _salaryHistory = [];
    private readonly List<ChecklistItem> _checklist = [];
    private readonly List<SecondaryAssignment> _secondaryAssignments = [];

    private Employee() { }

    public string EmployeeNumber { get; private set; } = default!;
    public PersonName Name { get; private set; } = default!;
    public string DisplayName { get; private set; } = default!;
    public string WorkEmail { get; private set; } = default!;
    public string? PersonalEmail { get; private set; }
    public string? MobilePhone { get; private set; }
    public DateOnly? DateOfBirth { get; private set; }
    public Gender Gender { get; private set; }
    public MaritalStatus MaritalStatus { get; private set; }
    public string? Nationality { get; private set; }
    public string? Religion { get; private set; }
    public Address? HomeAddress { get; private set; }
    public string? EmergencyContactName { get; private set; }
    public string? EmergencyContactPhone { get; private set; }
    public string? PhotoUrl { get; private set; }
    public EmploymentStatus Status { get; private set; }
    public EmploymentType EmploymentType { get; private set; }
    public DateOnly HireDate { get; private set; }
    public DateOnly? ProbationEndDate { get; private set; }
    public DateOnly? ConfirmationDate { get; private set; }
    public DateOnly? NoticeDate { get; private set; }
    public DateOnly? LastWorkingDate { get; private set; }
    public TerminationType? TerminationType { get; private set; }
    public string? TerminationReason { get; private set; }
    public bool IsFinalSettlementDone { get; private set; }
    /// <summary>Hire date of the previous period of employment, for a rehired employee.</summary>
    public DateOnly? PreviousHireDate { get; private set; }
    /// <summary>First registration with the national pension / social-security scheme (GOSI, GPSSA); decides which contribution rates apply.</summary>
    public DateOnly? PensionRegistrationDate { get; private set; }
    public SgShgFund SgShgFund { get; private set; }
    public SgPassType SgPassType { get; private set; }

    public StatutoryProfile StatutoryProfile => new(PensionRegistrationDate, SgShgFund, SgPassType);

    public void SetStatutoryDetails(DateOnly? pensionRegistrationDate, SgShgFund shgFund, SgPassType passType)
    {
        Rule.Ensure(pensionRegistrationDate is null || DateOfBirth is null || pensionRegistrationDate > DateOfBirth, "invalid_registration_date",
            "The scheme registration date must be after the date of birth.");
        PensionRegistrationDate = pensionRegistrationDate;
        SgShgFund = shgFund;
        SgPassType = passType;
    }
    public int RehireCount { get; private set; }
    public string? NationalIdNumber { get; private set; }
    public string? TaxIdNumber { get; private set; }
    public string? SocialSecurityNumber { get; private set; }
    /// <summary>Tenant-defined custom field values (JSON object keyed by field key).</summary>
    public string CustomFieldsJson { get; private set; } = "{}";
    public Guid? UserId { get; private set; }

    // Denormalized current job (kept in sync with the effective job assignment for fast filtering).
    public Guid LegalEntityId { get; private set; }
    public Guid? BranchId { get; private set; }
    public Guid DepartmentId { get; private set; }
    public Guid? TeamId { get; private set; }
    public Guid? PositionId { get; private set; }
    public Guid? GradeId { get; private set; }
    public Guid? ManagerId { get; private set; }
    /// <summary>Dotted-line (functional) manager, possibly in another company.</summary>
    public Guid? FunctionalManagerId { get; private set; }
    public Guid? CostCenterId { get; private set; }
    public string JobTitle { get; private set; } = default!;
    public string CountryCode { get; private set; } = default!;

    public IReadOnlyCollection<Dependent> Dependents => _dependents.AsReadOnly();
    public IReadOnlyCollection<EmployeeDocument> Documents => _documents.AsReadOnly();
    public IReadOnlyCollection<BankAccount> BankAccounts => _bankAccounts.AsReadOnly();
    public IReadOnlyCollection<EmploymentContract> Contracts => _contracts.AsReadOnly();
    public IReadOnlyCollection<JobAssignment> JobHistory => _jobHistory.AsReadOnly();
    public IReadOnlyCollection<EmployeeDimensionValue> Dimensions => _dimensions.AsReadOnly();
    public IReadOnlyCollection<SalaryRecord> SalaryHistory => _salaryHistory.AsReadOnly();
    public IReadOnlyCollection<ChecklistItem> Checklist => _checklist.AsReadOnly();
    public IReadOnlyCollection<SecondaryAssignment> SecondaryAssignments => _secondaryAssignments.AsReadOnly();

    public bool IsActiveEmployee => Status is EmploymentStatus.Probation or EmploymentStatus.Active or EmploymentStatus.OnNotice;

    public static Employee Hire(Guid tenantId, string employeeNumber, PersonName name, string workEmail, DateOnly hireDate,
        EmploymentType employmentType, JobDetails job, string countryCode, int probationMonths, Gender gender = Gender.Unspecified,
        DateOnly? dateOfBirth = null, string? nationality = null, string? mobilePhone = null)
    {
        Guard.NotEmpty(name.FirstName, "First name", 100);
        Guard.NotEmpty(name.LastName, "Last name", 100);
        Rule.Ensure(dateOfBirth is null || dateOfBirth.Value.AddYears(14) <= hireDate, "minimum_age", "Employee must be at least 14 years old on hire date.");
        var employee = new Employee
        {
            TenantId = tenantId,
            EmployeeNumber = Guard.NotEmpty(employeeNumber, nameof(employeeNumber), 50),
            Name = name,
            DisplayName = name.FullName,
            WorkEmail = Guard.NotEmpty(workEmail, nameof(workEmail), 256).ToLowerInvariant(),
            HireDate = hireDate,
            EmploymentType = employmentType,
            Gender = gender,
            DateOfBirth = dateOfBirth,
            Nationality = nationality,
            MobilePhone = mobilePhone,
            CountryCode = countryCode.ToUpperInvariant(),
            Status = probationMonths > 0 ? EmploymentStatus.Probation : EmploymentStatus.Active,
            ProbationEndDate = probationMonths > 0 ? hireDate.AddMonths(probationMonths).AddDays(-1) : null,
            ConfirmationDate = probationMonths > 0 ? null : hireDate
        };
        employee.ApplyJob(job, hireDate, JobChangeReason.Hire, null);
        employee.Raise(new EmployeeHired(tenantId, employee.Id, employee.EmployeeNumber, hireDate, job.LegalEntityId, job.ManagerId));
        return employee;
    }

    public void UpdatePersonalInfo(PersonName name, string? personalEmail, string? mobilePhone, DateOnly? dob, Gender gender,
        MaritalStatus marital, string? nationality, string? religion, Address? homeAddress, string? emergencyName, string? emergencyPhone)
    {
        Guard.NotEmpty(name.FirstName, "First name", 100);
        Guard.NotEmpty(name.LastName, "Last name", 100);
        Name = name;
        DisplayName = name.FullName;
        PersonalEmail = personalEmail;
        MobilePhone = mobilePhone;
        DateOfBirth = dob;
        Gender = gender;
        MaritalStatus = marital;
        Nationality = nationality;
        Religion = religion;
        HomeAddress = homeAddress;
        EmergencyContactName = emergencyName;
        EmergencyContactPhone = emergencyPhone;
        Raise(new EmployeeProfileUpdated(TenantId, Id));
    }

    /// <summary>
    /// GDPR erasure: irreversibly replaces personal data with placeholders while keeping the record (and its payroll/statutory history)
    /// for legally required retention. Only allowed for separated employees.
    /// </summary>
    public void Anonymize(DateTime at)
    {
        Rule.Ensure(Status == EmploymentStatus.Terminated, "not_terminated", "Only separated employees can be anonymised.");
        var token = "ANON-" + Id.ToString("N")[..8].ToUpperInvariant();
        Name = new PersonName("Former", null, "Employee", null);
        DisplayName = $"Former employee {token}";
        WorkEmail = $"{token.ToLowerInvariant()}@anonymised.invalid";
        PersonalEmail = null; MobilePhone = null; DateOfBirth = null; Religion = null; HomeAddress = null;
        EmergencyContactName = null; EmergencyContactPhone = null; PhotoUrl = null; Nationality = null;
        NationalIdNumber = null; TaxIdNumber = null; SocialSecurityNumber = null; CustomFieldsJson = "{}";
        MaritalStatus = default; Gender = default; TerminationReason = null; UserId = null;
        _dependents.Clear();
        _documents.Clear();
        _bankAccounts.Clear();
        Raise(new EmployeeAnonymized(TenantId, Id, at));
    }

    public void SetIdentifiers(string? nationalId, string? taxId, string? socialSecurity)
    {
        NationalIdNumber = nationalId;
        TaxIdNumber = taxId;
        SocialSecurityNumber = socialSecurity;
    }

    public void UpdateWorkEmail(string email) => WorkEmail = Guard.NotEmpty(email, nameof(email), 256).ToLowerInvariant();
    public void SetPhoto(string? url) => PhotoUrl = url;
    public void SetCustomFields(string json) => CustomFieldsJson = string.IsNullOrWhiteSpace(json) ? "{}" : json;
    public void LinkUser(Guid? userId) => UserId = userId;

    // ---------- Dependents ----------
    public Dependent AddDependent(string name, DependentRelation relation, DateOnly? dob, Gender gender, string? nationality, bool insured)
    {
        Rule.Ensure(relation != DependentRelation.Spouse || _dependents.Count(d => d.Relation == DependentRelation.Spouse) < 4,
            "spouse_limit", "Too many spouses recorded.");
        var dependent = new Dependent(TenantId, name, relation, dob, gender, nationality, insured);
        _dependents.Add(dependent);
        return dependent;
    }

    public void RemoveDependent(Guid dependentId) => _dependents.RemoveAll(d => d.Id == dependentId);

    // ---------- Documents ----------
    public EmployeeDocument AddDocument(string type, string number, string? issuingCountry, DateOnly? issueDate, DateOnly? expiryDate, Guid? fileId)
    {
        Rule.Ensure(!_documents.Any(d => d.DocumentType.Equals(type, StringComparison.OrdinalIgnoreCase) && d.Number == number),
            "duplicate_document", "This document is already recorded.");
        var doc = new EmployeeDocument(TenantId, type, number, issuingCountry, issueDate, expiryDate, fileId);
        _documents.Add(doc);
        return doc;
    }

    public void RenewDocument(Guid documentId, string number, DateOnly? issueDate, DateOnly? expiryDate, Guid? fileId)
    {
        var doc = _documents.FirstOrDefault(d => d.Id == documentId) ?? throw new NotFoundException("Document", documentId);
        doc.Renew(number, issueDate, expiryDate, fileId);
    }

    public void RemoveDocument(Guid documentId) => _documents.RemoveAll(d => d.Id == documentId);

    // ---------- Bank accounts ----------
    public BankAccount AddBankAccount(string bankName, string accountName, string accountNumber, string? iban, string? routingCode,
        string? swift, string currency, bool makePrimary)
    {
        var account = new BankAccount(TenantId, bankName, accountName, accountNumber, iban, routingCode, swift, currency);
        _bankAccounts.Add(account);
        if (makePrimary || _bankAccounts.Count == 1) SetPrimaryBankAccount(account.Id);
        Raise(new EmployeeBankAccountChanged(TenantId, Id));
        return account;
    }

    public void SetPrimaryBankAccount(Guid accountId)
    {
        Rule.Ensure(_bankAccounts.Any(a => a.Id == accountId), "account_missing", "Bank account not found.");
        foreach (var a in _bankAccounts) a.IsPrimary = a.Id == accountId;
    }

    public void RemoveBankAccount(Guid accountId)
    {
        var account = _bankAccounts.FirstOrDefault(a => a.Id == accountId) ?? throw new NotFoundException("BankAccount", accountId);
        Rule.Ensure(!account.IsPrimary || _bankAccounts.Count == 1, "primary_account", "Set another primary account before removing this one.");
        _bankAccounts.Remove(account);
        Raise(new EmployeeBankAccountChanged(TenantId, Id));
    }

    public BankAccount? PrimaryBankAccount => _bankAccounts.FirstOrDefault(a => a.IsPrimary);

    // ---------- Contracts ----------
    public EmploymentContract AddContract(string number, ContractType type, EmploymentType employmentType, DateOnly from, DateOnly? to,
        int noticeDays, int probationMonths, decimal weeklyHours, Guid? fileId)
    {
        var current = _contracts.EffectiveOn(from);
        current?.Close(from.AddDays(-1));
        var contract = new EmploymentContract(TenantId, number, type, employmentType, from, to, noticeDays, probationMonths, weeklyHours, fileId);
        _contracts.Add(contract);
        EmploymentType = employmentType;
        return contract;
    }

    public EmploymentContract? CurrentContract(DateOnly asOf) => _contracts.EffectiveOn(asOf);

    // ---------- Second-company assignments ----------
    public SecondaryAssignment AddSecondaryAssignment(Guid legalEntityId, Guid? departmentId, Guid? positionId, Guid? managerId, string jobTitle,
        AssignmentKind kind, DateOnly start, DateOnly? end, decimal fte, decimal rechargePercent, bool paidByHost, string? notes)
    {
        Rule.Ensure(IsActiveEmployee, "not_active", "Only a current employee can take a role in another company.");
        Rule.Ensure(legalEntityId != LegalEntityId, "same_company", "The assignment must be in a company other than the employee’s own.");
        Rule.Ensure(managerId != Id, "self_manager", "An employee cannot manage themselves.");
        var assignment = new SecondaryAssignment(TenantId, legalEntityId, departmentId, positionId, managerId, jobTitle, kind, start, end, fte,
            rechargePercent, paidByHost, notes);
        EnsureFte(assignment, null);
        _secondaryAssignments.Add(assignment);
        Raise(new SecondaryAssignmentChanged(TenantId, Id, legalEntityId));
        return assignment;
    }

    public void UpdateSecondaryAssignment(Guid assignmentId, Guid? departmentId, Guid? positionId, Guid? managerId, string jobTitle, DateOnly start,
        DateOnly? end, decimal fte, decimal rechargePercent, bool paidByHost, string? notes)
    {
        var a = _secondaryAssignments.SingleOrDefault(x => x.Id == assignmentId) ?? throw new NotFoundException("SecondaryAssignment", assignmentId);
        Rule.Ensure(managerId != Id, "self_manager", "An employee cannot manage themselves.");
        a.Update(departmentId, positionId, managerId, jobTitle, start, end, fte, rechargePercent, paidByHost, notes);
        EnsureFte(a, a.Id);
        Raise(new SecondaryAssignmentChanged(TenantId, Id, a.LegalEntityId));
    }

    public void EndSecondaryAssignment(Guid assignmentId, DateOnly end)
    {
        var a = _secondaryAssignments.SingleOrDefault(x => x.Id == assignmentId) ?? throw new NotFoundException("SecondaryAssignment", assignmentId);
        a.End(end);
        Raise(new SecondaryAssignmentChanged(TenantId, Id, a.LegalEntityId));
    }

    public void RemoveSecondaryAssignment(Guid assignmentId)
    {
        var a = _secondaryAssignments.SingleOrDefault(x => x.Id == assignmentId) ?? throw new NotFoundException("SecondaryAssignment", assignmentId);
        _secondaryAssignments.Remove(a);
        Raise(new SecondaryAssignmentChanged(TenantId, Id, a.LegalEntityId));
    }

    /// <summary>The host-paid share of the employee’s time on a date (0 when no host pays).</summary>
    public decimal HostPaidFte(DateOnly date) => _secondaryAssignments.Where(a => a.PaidByHost && a.IsActiveOn(date)).Sum(a => a.Fte);

    // Overlapping assignments may not add up to more than a full-time role (a full-time secondment leaves the home job at 0).
    private void EnsureFte(SecondaryAssignment candidate, Guid? self)
    {
        var others = _secondaryAssignments.Where(a => a.Id != self && a.Id != candidate.Id).ToList();
        var points = others.Select(a => a.StartDate).Append(candidate.StartDate).Where(d => candidate.IsActiveOn(d)).Distinct();
        foreach (var d in points)
        {
            var total = candidate.Fte + others.Where(a => a.IsActiveOn(d)).Sum(a => a.Fte);
            Rule.Ensure(total <= 1, "fte_exceeded", $"Assignments on {d:yyyy-MM-dd} would add up to {total:0.##} FTE; together they may not exceed a full-time role.");
        }
    }

    // ---------- Job ----------
    public JobAssignment? CurrentJob(DateOnly asOf) => _jobHistory.EffectiveOn(asOf);

    /// <summary>Earliest future job record not yet reflected on the employee (scheduled transfer, promotion or manager change).</summary>
    public DateOnly? PendingJobFrom { get; private set; }

    /// <summary>
    /// Records a job change. With <paramref name="today"/> given and a later effective date, the change is only scheduled: the employee keeps
    /// their current unit, manager and dimensions until <see cref="ApplyScheduledJob"/> runs on that date.
    /// </summary>
    private bool ApplyJob(JobDetails job, DateOnly effectiveFrom, JobChangeReason reason, string? notes, DateOnly? today = null)
    {
        Rule.Ensure(job.ManagerId != Id, "self_manager", "An employee cannot be their own manager.");
        Rule.Ensure(job.FunctionalManagerId != Id, "self_manager", "An employee cannot be their own functional manager.");
        Guard.NotEmpty(job.JobTitle, "Job title", 200);
        var current = _jobHistory.OrderByDescending(j => j.EffectiveFrom).FirstOrDefault(j => j.EffectiveTo is null);
        // Unchanged dimensions carry over from the current assignment.
        job = job with { Dimensions = job.Dimensions ?? _dimensions.ToDictionary(d => d.DimensionId, d => d.DimensionValueId) };
        if (current is not null)
        {
            Rule.Ensure(effectiveFrom > current.EffectiveFrom, "backdated_job", "Job change must be effective after the current assignment start date.");
            current.Close(effectiveFrom.AddDays(-1));
        }
        _jobHistory.Add(new JobAssignment(TenantId, job, effectiveFrom, reason, notes));
        if (today is { } t && effectiveFrom > t)
        {
            PendingJobFrom = PendingJobFrom is { } p && p < effectiveFrom ? p : effectiveFrom;
            return false;
        }
        Snapshot(job);
        SetDimensions(job.Dimensions!);
        return true;
    }

    private void Snapshot(JobDetails job)
    {
        LegalEntityId = job.LegalEntityId;
        BranchId = job.BranchId;
        DepartmentId = job.DepartmentId;
        TeamId = job.TeamId;
        PositionId = job.PositionId;
        GradeId = job.GradeId;
        ManagerId = job.ManagerId;
        FunctionalManagerId = job.FunctionalManagerId;
        CostCenterId = job.CostCenterId;
        JobTitle = job.JobTitle;
    }

    /// <summary>
    /// Brings the employee in line with the job record effective <paramref name="today"/> once a scheduled change is due.
    /// <paramref name="dimensionOfValue"/> maps dimension values to their dimension; <paramref name="countryCode"/> is the new entity's country.
    /// </summary>
    public bool ApplyScheduledJob(DateOnly today, IReadOnlyDictionary<Guid, Guid> dimensionOfValue, string? countryCode)
    {
        if (PendingJobFrom is null || PendingJobFrom > today) return false;
        var job = CurrentJob(today);
        if (job is not null)
        {
            Snapshot(new JobDetails(job.LegalEntityId, job.BranchId, job.DepartmentId, job.TeamId, job.PositionId, job.GradeId, job.ManagerId, job.CostCenterId,
                job.JobTitle, job.FunctionalManagerId));
            SetDimensions(job.DimensionValues.Where(dimensionOfValue.ContainsKey).ToDictionary(v => dimensionOfValue[v], v => v));
            if (!string.IsNullOrWhiteSpace(countryCode)) CountryCode = countryCode.ToUpperInvariant();
        }
        PendingJobFrom = _jobHistory.Where(j => j.EffectiveFrom > today).Select(j => (DateOnly?)j.EffectiveFrom).Min();
        return job is not null;
    }

    /// <summary>Sets one dimension on the current job record without a job change (data correction, initial classification).</summary>
    public void AssignDimension(Guid dimensionId, Guid valueId)
    {
        var values = _dimensions.ToDictionary(d => d.DimensionId, d => d.DimensionValueId);
        values[dimensionId] = valueId;
        SetDimensions(values);
        // The record in force now: before any scheduled change, else the open one.
        _jobHistory.Where(j => PendingJobFrom is not { } p || j.EffectiveFrom < p).MaxBy(j => j.EffectiveFrom)?.SetDimensionValues(values.Values);
    }

    /// <summary>
    /// Replaces the dimension values of the record in force now (a data correction: no new job history entry).
    /// Dimensions left out are cleared.
    /// </summary>
    public void CorrectDimensions(IReadOnlyDictionary<Guid, Guid> values)
    {
        SetDimensions(values);
        _jobHistory.Where(j => PendingJobFrom is not { } p || j.EffectiveFrom < p).MaxBy(j => j.EffectiveFrom)?.SetDimensionValues(values.Values);
    }

    private void SetDimensions(IReadOnlyDictionary<Guid, Guid> values)
    {
        _dimensions.RemoveAll(d => !values.ContainsKey(d.DimensionId));
        foreach (var (dimensionId, valueId) in values)
        {
            var existing = _dimensions.FirstOrDefault(d => d.DimensionId == dimensionId);
            if (existing is null) _dimensions.Add(new EmployeeDimensionValue(TenantId, dimensionId, valueId));
            else existing.Change(valueId);
        }
    }

    /// <param name="today">When given and earlier than <paramref name="effectiveFrom"/>, the transfer is scheduled rather than applied now.</param>
    public void Transfer(JobDetails newJob, DateOnly effectiveFrom, string? notes, string? newCountryCode = null, DateOnly? today = null)
    {
        EnsureActive();
        var old = (LegalEntityId, DepartmentId, BranchId);
        var applied = ApplyJob(newJob, effectiveFrom, JobChangeReason.Transfer, notes, today);
        if (applied && newCountryCode is not null) CountryCode = newCountryCode.ToUpperInvariant();
        Raise(new EmployeeTransferred(TenantId, Id, old.LegalEntityId, newJob.LegalEntityId, old.DepartmentId, newJob.DepartmentId, effectiveFrom));
    }

    public void Promote(JobDetails newJob, DateOnly effectiveFrom, string? notes, DateOnly? today = null)
    {
        EnsureActive();
        var oldGrade = GradeId;
        ApplyJob(newJob, effectiveFrom, JobChangeReason.Promotion, notes, today);
        Raise(new EmployeePromoted(TenantId, Id, oldGrade, newJob.GradeId, newJob.JobTitle, effectiveFrom));
    }

    public void ChangeManager(Guid? managerId, DateOnly effectiveFrom)
    {
        var current = CurrentJob(effectiveFrom) ?? throw new DomainException("Employee has no current job.");
        ApplyJob(new JobDetails(current.LegalEntityId, current.BranchId, current.DepartmentId, current.TeamId, current.PositionId,
            current.GradeId, managerId, current.CostCenterId, current.JobTitle, current.FunctionalManagerId), effectiveFrom, JobChangeReason.Reorganization, null);
    }

    // ---------- Salary ----------
    public SalaryRecord? CurrentSalary(DateOnly asOf) => _salaryHistory.EffectiveOn(asOf);

    public SalaryRecord ChangeSalary(string currency, DateOnly effectiveFrom, SalaryChangeReason reason,
        IEnumerable<(string Code, decimal Amount)> components, Guid? structureId = null, string? notes = null)
    {
        Rule.Ensure(Status != EmploymentStatus.Terminated, "terminated", "Cannot change salary of a terminated employee.");
        var open = _salaryHistory.OrderByDescending(s => s.EffectiveFrom).FirstOrDefault(s => s.EffectiveTo is null);
        decimal? oldGross = open?.MonthlyGross;
        if (open is not null)
        {
            Rule.Ensure(effectiveFrom > open.EffectiveFrom, "backdated_salary", "Salary change must be effective after the current salary start date.");
            open.Close(effectiveFrom.AddDays(-1));
        }
        var record = new SalaryRecord(TenantId, currency, effectiveFrom, reason, components, structureId, notes);
        _salaryHistory.Add(record);
        Raise(new EmployeeSalaryChanged(TenantId, Id, oldGross, record.MonthlyGross, record.Currency, effectiveFrom, reason));
        return record;
    }

    // ---------- Probation ----------
    public void ConfirmProbation(DateOnly confirmationDate)
    {
        Rule.Ensure(Status == EmploymentStatus.Probation, "not_on_probation", "Employee is not on probation.");
        Status = EmploymentStatus.Active;
        ConfirmationDate = confirmationDate;
        Raise(new EmployeeProbationConfirmed(TenantId, Id, confirmationDate));
    }

    public void ExtendProbation(DateOnly newEndDate)
    {
        Rule.Ensure(Status == EmploymentStatus.Probation, "not_on_probation", "Employee is not on probation.");
        Rule.Ensure(ProbationEndDate is null || newEndDate > ProbationEndDate, "invalid_extension", "New probation end must be later than the current one.");
        Rule.Ensure(newEndDate <= HireDate.AddMonths(6).AddDays(-1) || CountryCode != "AE", "uae_probation_limit", "UAE law limits probation to 6 months.");
        ProbationEndDate = newEndDate;
    }

    // ---------- Separation ----------
    public void Separate(TerminationType type, DateOnly noticeDate, DateOnly lastWorkingDate, string reason)
    {
        EnsureActive();
        Rule.Ensure(lastWorkingDate >= noticeDate, "invalid_lwd", "Last working date must be on or after notice date.");
        Rule.Ensure(lastWorkingDate >= HireDate, "lwd_before_hire", "Last working date cannot be before hire date.");
        Status = EmploymentStatus.OnNotice;
        TerminationType = type;
        NoticeDate = noticeDate;
        LastWorkingDate = lastWorkingDate;
        TerminationReason = Guard.NotEmpty(reason, nameof(reason), 1000);
        Raise(new EmployeeSeparationInitiated(TenantId, Id, type, lastWorkingDate));
    }

    public void WithdrawSeparation()
    {
        Rule.Ensure(Status == EmploymentStatus.OnNotice, "not_on_notice", "Employee is not serving notice.");
        Status = ConfirmationDate is null ? EmploymentStatus.Probation : EmploymentStatus.Active;
        TerminationType = null;
        NoticeDate = null;
        LastWorkingDate = null;
        TerminationReason = null;
        _checklist.RemoveAll(c => c.Kind == ChecklistKind.Offboarding && !c.IsCompleted);
    }

    /// <summary>Completes the separation. <paramref name="outstandingAssets"/> blocks completion when asset clearance is enforced.</summary>
    public void CompleteSeparation(DateOnly today, int outstandingAssets, bool enforceAssetClearance)
    {
        Rule.Ensure(Status == EmploymentStatus.OnNotice, "not_on_notice", "Employee must be serving notice to complete separation.");
        Rule.Ensure(LastWorkingDate is not null && today >= LastWorkingDate, "before_lwd", "Separation can only be completed on or after the last working date.");
        Rule.Ensure(!enforceAssetClearance || outstandingAssets == 0, "assets_outstanding",
            $"{outstandingAssets} asset(s) must be returned before final settlement.");
        Rule.Ensure(_checklist.Where(c => c.Kind == ChecklistKind.Offboarding && c.IsBlocking).All(c => c.IsCompleted),
            "checklist_incomplete", "All blocking offboarding tasks must be completed.");
        Status = EmploymentStatus.Terminated;
        foreach (var job in _jobHistory.Where(j => j.EffectiveTo is null)) job.Close(LastWorkingDate!.Value);
        foreach (var sal in _salaryHistory.Where(s => s.EffectiveTo is null)) sal.Close(LastWorkingDate!.Value);
        foreach (var c in _contracts.Where(c => c.EffectiveTo is null || c.EffectiveTo > LastWorkingDate)) c.Close(LastWorkingDate!.Value);
        foreach (var a in _secondaryAssignments.Where(a => a.EndDate is null || a.EndDate > LastWorkingDate))
            if (a.StartDate <= LastWorkingDate) a.End(LastWorkingDate!.Value);
        _secondaryAssignments.RemoveAll(a => a.StartDate > LastWorkingDate);
        Raise(new EmployeeTerminated(TenantId, Id, TerminationType!.Value, LastWorkingDate!.Value));
    }

    public void MarkFinalSettlementDone()
    {
        Rule.Ensure(Status == EmploymentStatus.Terminated, "not_terminated", "Final settlement requires a terminated employee.");
        IsFinalSettlementDone = true;
    }

    /// <summary>Gives the employee a new number (e.g. the new company's numbering after an inter-company transfer).</summary>
    public void ChangeNumber(string number) => EmployeeNumber = Guard.NotEmpty(number, nameof(number), 30);

    /// <summary>
    /// Re-employs a former employee under the same record: a new hire date and job, probation again, and the previous separation cleared.
    /// The earlier period stays in the job, salary and contract history; <see cref="PreviousHireDate"/> keeps its start.
    /// </summary>
    public void Rehire(DateOnly hireDate, JobDetails job, string countryCode, EmploymentType employmentType, DateOnly? probationEnd)
    {
        Rule.Ensure(Status == EmploymentStatus.Terminated, "not_terminated", "Only a former employee can be rehired.");
        Rule.Ensure(LastWorkingDate is null || hireDate > LastWorkingDate, "rehire_before_exit", "The rehire date must be after the last working date.");
        PreviousHireDate = HireDate;
        HireDate = hireDate;
        RehireCount++;
        Status = probationEnd is null ? EmploymentStatus.Active : EmploymentStatus.Probation;
        ProbationEndDate = probationEnd;
        ConfirmationDate = probationEnd is null ? hireDate : null;
        NoticeDate = null;
        LastWorkingDate = null;
        TerminationType = null;
        TerminationReason = null;
        IsFinalSettlementDone = false;
        EmploymentType = employmentType;
        PendingJobFrom = null;
        foreach (var j in _jobHistory.Where(j => j.EffectiveTo is null || j.EffectiveTo >= hireDate)) j.Close(hireDate.AddDays(-1));
        job = job with { Dimensions = job.Dimensions ?? new Dictionary<Guid, Guid>() };
        _jobHistory.Add(new JobAssignment(TenantId, job, hireDate, JobChangeReason.Rehire, "Rehired"));
        Snapshot(job);
        SetDimensions(job.Dimensions!);
        CountryCode = countryCode.ToUpperInvariant();
        Raise(new EmployeeRehired(TenantId, Id, hireDate));
    }

    public void Suspend() { EnsureActive(); Status = EmploymentStatus.Suspended; }
    public void Reinstate()
    {
        Rule.Ensure(Status == EmploymentStatus.Suspended, "not_suspended", "Employee is not suspended.");
        Status = ConfirmationDate is null ? EmploymentStatus.Probation : EmploymentStatus.Active;
    }

    // ---------- Checklists ----------
    public ChecklistItem AddChecklistItem(ChecklistKind kind, string title, string? ownerRole, DateOnly? dueDate, bool blocking)
    {
        var item = new ChecklistItem(TenantId, kind, title, ownerRole, dueDate, blocking, _checklist.Count(c => c.Kind == kind) + 1);
        _checklist.Add(item);
        return item;
    }

    public void CompleteChecklistItem(Guid itemId, string by, DateTime at)
    {
        var item = _checklist.FirstOrDefault(c => c.Id == itemId) ?? throw new NotFoundException("ChecklistItem", itemId);
        item.Complete(by, at);
        if (item.Kind == ChecklistKind.Onboarding && _checklist.Where(c => c.Kind == ChecklistKind.Onboarding).All(c => c.IsCompleted))
            Raise(new EmployeeOnboardingCompleted(TenantId, Id));
    }

    public void ReopenChecklistItem(Guid itemId) =>
        (_checklist.FirstOrDefault(c => c.Id == itemId) ?? throw new NotFoundException("ChecklistItem", itemId)).Reopen();

    // ---------- Derived ----------
    public decimal YearsOfService(DateOnly asOf)
    {
        var end = LastWorkingDate is not null && LastWorkingDate < asOf ? LastWorkingDate.Value : asOf;
        return Math.Max(0, (end.DayNumber - HireDate.DayNumber + 1) / 365.25m);
    }

    public int? AgeOn(DateOnly date)
    {
        if (DateOfBirth is null) return null;
        var age = date.Year - DateOfBirth.Value.Year;
        if (DateOfBirth.Value.AddYears(age) > date) age--;
        return age;
    }

    private void EnsureActive() =>
        Rule.Ensure(IsActiveEmployee || Status == EmploymentStatus.Suspended, "employee_inactive", "Employee is not active.");
}
