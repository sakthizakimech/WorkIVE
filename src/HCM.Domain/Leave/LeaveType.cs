using HCM.Domain.Common;
using HCM.Domain.Employees;

namespace HCM.Domain.Leave;

public enum LeaveUnit { Day = 0, Hour = 1 }
public enum AccrualFrequency { AnnualUpfront = 0, Monthly = 1, Quarterly = 2, None = 3 }
public enum LeaveLedgerEntryType { Opening = 0, Accrual = 1, Taken = 2, Adjustment = 3, CarryForward = 4, Expiry = 5, Encashment = 6, Reversal = 7 }

public sealed class LeaveType : TenantEntity, IAggregateRoot
{
    private LeaveType() { }

    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public string Color { get; private set; } = "#6366F1";
    public bool IsPaid { get; private set; } = true;
    public LeaveUnit Unit { get; private set; }
    /// <summary>Restricts to a country (null = all).</summary>
    public string? CountryCode { get; private set; }
    public Guid? LegalEntityId { get; private set; }
    public Gender? GenderRestriction { get; private set; }
    public bool AllowHalfDay { get; private set; } = true;
    public bool AllowNegativeBalance { get; private set; }
    public decimal MaxNegativeBalance { get; private set; }
    public int? MaxConsecutiveDays { get; private set; }
    public int MinNoticeDays { get; private set; }
    public int? RequireAttachmentAfterDays { get; private set; }
    public bool CountWeekends { get; private set; }
    public bool CountHolidays { get; private set; }
    public bool AllowOverlapWithTeam { get; private set; } = true;
    /// <summary>Maximum percentage of a department allowed on leave on the same day (null = no limit).</summary>
    public int? MaxTeamAbsencePercent { get; private set; }
    public bool IsBalanceTracked { get; private set; } = true;
    public bool AvailableDuringProbation { get; private set; } = true;
    public int? MaxTimesPerYear { get; private set; }
    /// <summary>Rule-engine expression controlling eligibility (e.g. "yearsOfService >= 1 && gender == 'Female'").</summary>
    public string? EligibilityExpression { get; private set; }
    public int SortOrder { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static LeaveType Create(Guid tenantId, string code, LocalizedText name, bool isPaid, string color = "#6366F1",
        string? countryCode = null, Guid? legalEntityId = null, LeaveUnit unit = LeaveUnit.Day) =>
        new()
        {
            TenantId = tenantId,
            Code = Guard.NotEmpty(code, nameof(code), 20).ToUpperInvariant(),
            Name = name,
            IsPaid = isPaid,
            Color = color,
            CountryCode = countryCode?.ToUpperInvariant(),
            LegalEntityId = legalEntityId,
            Unit = unit
        };

    public void Configure(bool allowHalfDay, bool allowNegative, decimal maxNegative, int? maxConsecutive, int minNoticeDays,
        int? attachmentAfterDays, bool countWeekends, bool countHolidays, bool allowOverlap, int? maxTeamAbsencePercent,
        bool balanceTracked, bool duringProbation, int? maxTimesPerYear, Gender? gender, string? eligibility)
    {
        Rule.Ensure(maxTeamAbsencePercent is null or (> 0 and <= 100), "invalid_percent", "Team absence limit must be between 1 and 100.");
        AllowHalfDay = allowHalfDay;
        AllowNegativeBalance = allowNegative;
        MaxNegativeBalance = allowNegative ? Guard.NotNegative(maxNegative, nameof(maxNegative)) : 0;
        MaxConsecutiveDays = maxConsecutive;
        MinNoticeDays = minNoticeDays;
        RequireAttachmentAfterDays = attachmentAfterDays;
        CountWeekends = countWeekends;
        CountHolidays = countHolidays;
        AllowOverlapWithTeam = allowOverlap;
        MaxTeamAbsencePercent = maxTeamAbsencePercent;
        IsBalanceTracked = balanceTracked;
        AvailableDuringProbation = duringProbation;
        MaxTimesPerYear = maxTimesPerYear;
        GenderRestriction = gender;
        EligibilityExpression = eligibility;
    }

    public void Rename(LocalizedText name, string color, bool isPaid, int sortOrder, bool isActive)
    {
        Name = name;
        Color = color;
        IsPaid = isPaid;
        SortOrder = sortOrder;
        IsActive = isActive;
    }

    public bool AppliesTo(string countryCode, Guid legalEntityId) =>
        IsActive && (CountryCode is null || CountryCode == countryCode) && (LegalEntityId is null || LegalEntityId == legalEntityId);
}

/// <summary>Effective-dated entitlement and accrual rules for a leave type within a scope.</summary>
public sealed class LeavePolicy : TenantEntity, IAggregateRoot, IEffectiveDated
{
    private LeavePolicy() { }

    public Guid LeaveTypeId { get; private set; }
    public string Name { get; private set; } = default!;
    public Guid? LegalEntityId { get; private set; }
    public Guid? GradeId { get; private set; }
    public EmploymentType? EmploymentType { get; private set; }
    public AccrualFrequency AccrualFrequency { get; private set; }
    /// <summary>Annual entitlement in days (or hours when the leave type unit is hours).</summary>
    public decimal AnnualEntitlement { get; private set; }
    /// <summary>Optional per-service-year tiers: years → entitlement. Highest matching tier wins.</summary>
    public Dictionary<int, decimal> ServiceTiers { get; private set; } = [];
    public bool ProRataOnJoin { get; private set; } = true;
    public bool ProRataOnExit { get; private set; } = true;
    public int MinServiceMonthsToAvail { get; private set; }
    public decimal MaxCarryForward { get; private set; }
    public int CarryForwardExpiryMonths { get; private set; }
    public decimal? MaxBalanceCap { get; private set; }
    public bool EncashmentAllowed { get; private set; }
    public decimal MaxEncashmentDaysPerYear { get; private set; }
    public bool EncashOnExit { get; private set; }
    public decimal RoundingStep { get; private set; } = 0.5m;
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }

    public static LeavePolicy Create(Guid tenantId, Guid leaveTypeId, string name, AccrualFrequency frequency, decimal annualEntitlement,
        DateOnly effectiveFrom, Guid? legalEntityId = null, Guid? gradeId = null) =>
        new()
        {
            TenantId = tenantId, LeaveTypeId = leaveTypeId, Name = Guard.NotEmpty(name, nameof(name)), AccrualFrequency = frequency,
            AnnualEntitlement = Guard.NotNegative(annualEntitlement, nameof(annualEntitlement)), EffectiveFrom = effectiveFrom,
            LegalEntityId = legalEntityId, GradeId = gradeId
        };

    public void Configure(bool proRataJoin, bool proRataExit, int minServiceMonths, decimal maxCarryForward, int carryForwardExpiryMonths,
        decimal? maxBalance, bool encashmentAllowed, decimal maxEncashmentDays, bool encashOnExit, decimal roundingStep,
        Dictionary<int, decimal>? serviceTiers, EmploymentType? employmentType)
    {
        Rule.Ensure(roundingStep is 0 or 0.25m or 0.5m or 1m, "invalid_rounding", "Rounding step must be 0, 0.25, 0.5 or 1.");
        ProRataOnJoin = proRataJoin;
        ProRataOnExit = proRataExit;
        MinServiceMonthsToAvail = minServiceMonths;
        MaxCarryForward = Guard.NotNegative(maxCarryForward, nameof(maxCarryForward));
        CarryForwardExpiryMonths = carryForwardExpiryMonths;
        MaxBalanceCap = maxBalance;
        EncashmentAllowed = encashmentAllowed;
        MaxEncashmentDaysPerYear = maxEncashmentDays;
        EncashOnExit = encashOnExit;
        RoundingStep = roundingStep;
        ServiceTiers = serviceTiers ?? [];
        EmploymentType = employmentType;
    }

    public void End(DateOnly date) => EffectiveTo = date;

    public decimal EntitlementFor(decimal yearsOfService)
    {
        var tier = ServiceTiers.Where(t => yearsOfService >= t.Key).OrderByDescending(t => t.Key).Select(t => (decimal?)t.Value).FirstOrDefault();
        return tier ?? AnnualEntitlement;
    }

    public decimal Round(decimal value) => RoundingStep == 0 ? Math.Round(value, 2) : Math.Floor(value / RoundingStep) * RoundingStep;

    public bool Matches(Guid legalEntityId, Guid? gradeId, EmploymentType employmentType) =>
        (LegalEntityId is null || LegalEntityId == legalEntityId) &&
        (GradeId is null || GradeId == gradeId) &&
        (EmploymentType is null || EmploymentType == employmentType);

    /// <summary>Specificity score: more specific policies win.</summary>
    public int Specificity => (LegalEntityId is null ? 0 : 4) + (GradeId is null ? 0 : 2) + (EmploymentType is null ? 0 : 1);
}

/// <summary>Immutable leave balance movement. Balance = sum of entries for employee/type/year.</summary>
public sealed class LeaveLedgerEntry : TenantEntity, IAggregateRoot
{
    private LeaveLedgerEntry() { }
    public Guid EmployeeId { get; private set; }
    public Guid LeaveTypeId { get; private set; }
    public int Year { get; private set; }
    public DateOnly EntryDate { get; private set; }
    public LeaveLedgerEntryType EntryType { get; private set; }
    /// <summary>Positive = credit, negative = debit.</summary>
    public decimal Amount { get; private set; }
    public Guid? ReferenceId { get; private set; }
    public DateOnly? ExpiresOn { get; private set; }
    public string? Notes { get; private set; }

    public static LeaveLedgerEntry Create(Guid tenantId, Guid employeeId, Guid leaveTypeId, int year, DateOnly date, LeaveLedgerEntryType type,
        decimal amount, Guid? referenceId = null, string? notes = null, DateOnly? expiresOn = null)
    {
        Rule.Ensure(amount != 0, "zero_entry", "Ledger amount cannot be zero.");
        var debitTypes = new[] { LeaveLedgerEntryType.Taken, LeaveLedgerEntryType.Expiry, LeaveLedgerEntryType.Encashment };
        Rule.Ensure(!debitTypes.Contains(type) || amount < 0, "debit_sign", $"{type} entries must be negative.");
        Rule.Ensure(type is not (LeaveLedgerEntryType.Accrual or LeaveLedgerEntryType.CarryForward or LeaveLedgerEntryType.Opening) || amount > 0,
            "credit_sign", $"{type} entries must be positive.");
        return new LeaveLedgerEntry
        {
            TenantId = tenantId, EmployeeId = employeeId, LeaveTypeId = leaveTypeId, Year = year, EntryDate = date, EntryType = type,
            Amount = amount, ReferenceId = referenceId, Notes = notes, ExpiresOn = expiresOn
        };
    }
}
