using HCM.Domain.Common;
using HCM.Domain.Employees;

namespace HCM.Domain.Payroll;

public enum GratuityDayBasis { Calendar365 = 0, Month30 = 1 }

/// <summary>Days of base pay per year of service from <see cref="FromYears"/> until the next slab starts.</summary>
public sealed record GratuitySlab(decimal FromYears, decimal DaysPerYear);

/// <summary>Share of the award paid on resignation once service reaches <see cref="FromYears"/>.</summary>
public sealed record GratuityFactor(decimal FromYears, decimal Factor);

/// <summary>
/// A company's own end-of-service scheme for a country or one company in it, used in place of the statutory calculation from its
/// effective date: slabs of days per year of service, the pay that counts, a minimum service, a cap in months of pay and the share
/// paid on resignation. Absconding forfeits the award.
/// </summary>
public sealed class GratuityRule : TenantEntity, IAggregateRoot
{
    private GratuityRule() { }

    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public string CountryCode { get; private set; } = default!;
    public Guid? LegalEntityId { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    /// <summary>Pay components that count; empty means the components flagged as counting for gratuity.</summary>
    public List<string> BaseComponents { get; private set; } = [];
    public GratuityDayBasis DayBasis { get; private set; }
    public decimal MinServiceYears { get; private set; }
    /// <summary>Cap in months of gross pay; null for no cap.</summary>
    public decimal? CapMonths { get; private set; }
    public List<GratuitySlab> Slabs { get; private set; } = [];
    /// <summary>Empty: resignation is paid in full.</summary>
    public List<GratuityFactor> ResignationFactors { get; private set; } = [];
    public bool ExcludeUnpaidLeave { get; private set; } = true;
    public bool IsActive { get; private set; } = true;

    public static GratuityRule Create(Guid tenantId, string code, string name, string countryCode, Guid? legalEntityId, DateOnly effectiveFrom)
    {
        var r = new GratuityRule { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 30).ToUpperInvariant(), CountryCode = Guard.NotEmpty(countryCode, nameof(countryCode), 2).ToUpperInvariant() };
        r.Name = Guard.NotEmpty(name, nameof(name), 200);
        r.LegalEntityId = legalEntityId;
        r.EffectiveFrom = effectiveFrom;
        return r;
    }

    public void Update(string name, DateOnly effectiveFrom, IEnumerable<string>? baseComponents, GratuityDayBasis dayBasis, decimal minServiceYears, decimal? capMonths,
        IEnumerable<GratuitySlab> slabs, IEnumerable<GratuityFactor>? resignationFactors, bool excludeUnpaidLeave, bool isActive)
    {
        var s = slabs.OrderBy(x => x.FromYears).ToList();
        if (s.Count == 0) throw new DomainException("A gratuity rule needs at least one slab.", "gratuity_slabs_required");
        if (s.Any(x => x.FromYears < 0 || x.DaysPerYear < 0) || s.Select(x => x.FromYears).Distinct().Count() != s.Count)
            throw new DomainException("Slabs need distinct, non-negative starting years and days.", "gratuity_slabs_invalid");
        var f = (resignationFactors ?? []).OrderBy(x => x.FromYears).ToList();
        if (f.Any(x => x.Factor is < 0 or > 1)) throw new DomainException("Resignation shares are between 0 and 1.", "gratuity_factor_invalid");
        if (minServiceYears < 0 || capMonths < 0) throw new DomainException("Minimum service and cap cannot be negative.");
        Name = Guard.NotEmpty(name, nameof(name), 200);
        EffectiveFrom = effectiveFrom;
        BaseComponents = (baseComponents ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim().ToUpperInvariant()).Distinct().ToList();
        DayBasis = dayBasis;
        MinServiceYears = minServiceYears;
        CapMonths = capMonths;
        Slabs = s;
        ResignationFactors = f;
        ExcludeUnpaidLeave = excludeUnpaidLeave;
        IsActive = isActive;
    }

    /// <summary>The award for a leaver: <paramref name="baseMonthly"/> is the pay that counts, <paramref name="grossMonthly"/> the cap basis.</summary>
    public EndOfServiceResult Calculate(DateOnly serviceFrom, DateOnly lastWorkingDate, decimal unpaidLeaveDays, decimal baseMonthly, decimal grossMonthly, TerminationType type)
    {
        var days = lastWorkingDate.DayNumber - serviceFrom.DayNumber + 1 - (ExcludeUnpaidLeave ? unpaidLeaveDays : 0);
        var years = Math.Max(0, days / 365m);
        var y = Math.Round(years, 4);
        if (type == TerminationType.Absconding) return new EndOfServiceResult(0, y, $"{Code}: absconding, award forfeited.");
        if (years < MinServiceYears) return new EndOfServiceResult(0, y, $"{Code}: under the minimum service of {MinServiceYears:0.##} year(s).");

        var daily = DayBasis == GratuityDayBasis.Month30 ? baseMonthly / 30m : baseMonthly * 12m / 365m;
        decimal full = 0;
        var parts = new List<string>();
        for (var i = 0; i < Slabs.Count; i++)
        {
            var from = Slabs[i].FromYears;
            var to = i + 1 < Slabs.Count ? Slabs[i + 1].FromYears : decimal.MaxValue;
            var inSlab = Math.Clamp(years - from, 0, to - from);
            if (inSlab <= 0) continue;
            full += daily * Slabs[i].DaysPerYear * inSlab;
            parts.Add($"{Slabs[i].DaysPerYear:0.##} × {inSlab:N4}");
        }
        var note = $"{Code}: daily {daily:N2} × ({string.Join(" + ", parts)}) = {full:N2}";
        if (CapMonths is { } cap && full > grossMonthly * cap)
        {
            full = grossMonthly * cap;
            note += $"; capped at {cap:0.##} months = {full:N2}";
        }
        if (type == TerminationType.Resignation && ResignationFactors.Count > 0)
        {
            var share = ResignationFactors.LastOrDefault(x => x.FromYears <= years)?.Factor ?? 0;
            full *= share;
            note += $"; resignation share {share:0.####}";
        }
        return new EndOfServiceResult(Math.Round(full, 2, MidpointRounding.AwayFromZero), y, note + ".");
    }
}

/// <summary>
/// Gratuity brought forward for an employee: the liability already accrued on a date (the provisions baseline), what was already paid
/// against the service (deducted from the final award) and, for service carried over from elsewhere, the date continuous service began.
/// </summary>
public sealed class GratuityOpening : TenantEntity, IAggregateRoot
{
    private GratuityOpening() { }

    public Guid EmployeeId { get; private set; }
    public DateOnly AsOfDate { get; private set; }
    public decimal AccruedAmount { get; private set; }
    public decimal AlreadyPaid { get; private set; }
    public DateOnly? ServiceFrom { get; private set; }
    public string? Notes { get; private set; }

    public static GratuityOpening Create(Guid tenantId, Guid employeeId) => new() { TenantId = tenantId, EmployeeId = employeeId };

    public void Set(DateOnly asOfDate, decimal accrued, decimal alreadyPaid, DateOnly? serviceFrom, string? notes)
    {
        if (accrued < 0 || alreadyPaid < 0) throw new DomainException("Amounts cannot be negative.");
        if (serviceFrom > asOfDate) throw new DomainException("Service cannot start after the opening date.");
        AsOfDate = asOfDate; AccruedAmount = accrued; AlreadyPaid = alreadyPaid; ServiceFrom = serviceFrom; Notes = notes?.Trim();
    }

    /// <summary>Records gratuity paid before the employee leaves (an advance).</summary>
    public void AddPaid(decimal amount)
    {
        if (amount <= 0) throw new DomainException("Amount must be positive.");
        AlreadyPaid += amount;
    }
}

public enum ProvisionKind { Gratuity = 0, Leave = 1 }

/// <summary>An employee's end-of-month liability for gratuity or unused leave, and its movement from the previous month.</summary>
public sealed class ProvisionEntry : TenantEntity, IAggregateRoot
{
    private ProvisionEntry() { }

    public Guid LegalEntityId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public int Year { get; private set; }
    public int Month { get; private set; }
    public ProvisionKind Kind { get; private set; }
    public decimal Closing { get; private set; }
    public decimal Movement { get; private set; }
    public string Currency { get; private set; } = default!;
    public Guid DepartmentId { get; private set; }
    public Guid? CostCenterId { get; private set; }
    public string? Basis { get; private set; }

    public static ProvisionEntry Create(Guid tenantId, Guid legalEntityId, Guid employeeId, int year, int month, ProvisionKind kind, decimal closing, decimal previous,
        string currency, Guid departmentId, Guid? costCenterId, string? basis) => new()
    {
        TenantId = tenantId, LegalEntityId = legalEntityId, EmployeeId = employeeId, Year = year, Month = month, Kind = kind,
        Closing = Math.Round(closing, 2), Movement = Math.Round(closing - previous, 2), Currency = currency, DepartmentId = departmentId, CostCenterId = costCenterId,
        Basis = basis is { Length: > 500 } ? basis[..500] : basis
    };
}
