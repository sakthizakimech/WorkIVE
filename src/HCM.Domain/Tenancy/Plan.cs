using HCM.Domain.Common;

namespace HCM.Domain.Tenancy;

public enum PlanTier { Free = 0, Basic = 1, Pro = 2, Enterprise = 3 }
public enum BillingCycle { Monthly = 1, Annual = 12 }

public sealed class PlanPrice : Entity
{
    private PlanPrice() { }
    internal PlanPrice(string currency, decimal monthly, decimal annual)
    {
        Currency = currency.ToUpperInvariant();
        MonthlyPerEmployee = Guard.NotNegative(monthly, nameof(monthly));
        AnnualPerEmployee = Guard.NotNegative(annual, nameof(annual));
    }

    public Guid PlanId { get; private set; }
    public string Currency { get; private set; } = default!;
    public decimal MonthlyPerEmployee { get; private set; }
    public decimal AnnualPerEmployee { get; private set; }

    public decimal PriceFor(BillingCycle cycle) => cycle == BillingCycle.Annual ? AnnualPerEmployee : MonthlyPerEmployee;
}

/// <summary>Subscription plan (global). Drives feature gating: modules, limits and features.</summary>
public sealed class Plan : Entity, IAggregateRoot
{
    private readonly List<PlanPrice> _prices = [];
    private Plan() { }

    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public PlanTier Tier { get; private set; }
    public string? Description { get; private set; }
    public int MaxEmployees { get; private set; }
    public int MaxUsers { get; private set; }
    public int StorageGb { get; private set; }
    public int TrialDays { get; private set; }
    public bool IsActive { get; private set; } = true;
    public bool IsPublic { get; private set; } = true;
    public int SortOrder { get; private set; }
    public List<string> Modules { get; private set; } = [];
    public List<string> Features { get; private set; } = [];
    public IReadOnlyCollection<PlanPrice> Prices => _prices.AsReadOnly();

    public static Plan Create(string code, string name, PlanTier tier, int maxEmployees, int maxUsers, int storageGb,
        int trialDays, IEnumerable<string> modules, IEnumerable<string> features, int sortOrder = 0, string? description = null) =>
        new()
        {
            Code = Guard.NotEmpty(code, nameof(code), 50).ToLowerInvariant(),
            Name = Guard.NotEmpty(name, nameof(name), 100),
            Tier = tier,
            MaxEmployees = maxEmployees,
            MaxUsers = maxUsers,
            StorageGb = storageGb,
            TrialDays = trialDays,
            Modules = modules.Distinct().ToList(),
            Features = features.Distinct().ToList(),
            SortOrder = sortOrder,
            Description = description
        };

    public void Update(string name, string? description, int maxEmployees, int maxUsers, int storageGb, int trialDays,
        IEnumerable<string> modules, IEnumerable<string> features, bool isActive, bool isPublic)
    {
        Name = Guard.NotEmpty(name, nameof(name), 100);
        Description = description;
        MaxEmployees = maxEmployees;
        MaxUsers = maxUsers;
        StorageGb = storageGb;
        TrialDays = trialDays;
        Modules = modules.Distinct().ToList();
        Features = features.Distinct().ToList();
        IsActive = isActive;
        IsPublic = isPublic;
    }

    public void SetPrice(string currency, decimal monthlyPerEmployee, decimal annualPerEmployee)
    {
        _prices.RemoveAll(p => p.Currency.Equals(currency, StringComparison.OrdinalIgnoreCase));
        _prices.Add(new PlanPrice(currency, monthlyPerEmployee, annualPerEmployee));
    }

    public PlanPrice GetPrice(string currency) =>
        _prices.FirstOrDefault(p => p.Currency.Equals(currency, StringComparison.OrdinalIgnoreCase))
        ?? throw new DomainException($"Plan {Code} has no price in {currency}.", "price_missing");

    public bool IncludesModule(string module) => Modules.Contains(module, StringComparer.OrdinalIgnoreCase);
    public bool IncludesFeature(string feature) => Features.Contains(feature, StringComparer.OrdinalIgnoreCase);
    public bool IsUnlimitedEmployees => MaxEmployees <= 0;
}
