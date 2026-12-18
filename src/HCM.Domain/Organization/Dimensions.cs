using HCM.Domain.Common;

namespace HCM.Domain.Organization;

/// <summary>
/// Where a dimension, dimension value or custom field applies: any of the listed companies (and those below them), regions (and their
/// sub-regions) or countries. All three empty means everywhere.
/// </summary>
public interface IAppliesTo
{
    List<Guid> LegalEntityIds { get; }
    List<Guid> RegionIds { get; }
    List<string> CountryCodes { get; }
}

public static class AppliesTo
{
    public static bool Everywhere(this IAppliesTo a) => a.LegalEntityIds.Count == 0 && a.RegionIds.Count == 0 && a.CountryCodes.Count == 0;
    internal static List<string> Countries(IEnumerable<string>? codes) =>
        (codes ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim().ToUpperInvariant()).Distinct().ToList();
}

/// <summary>
/// An analysis dimension the tenant defines (business unit, division, function, project, product line…).
/// Values form a hierarchy; employees carry one value per dimension on their job record.
/// </summary>
public sealed class Dimension : TenantEntity, IAggregateRoot, IAppliesTo
{
    private Dimension() { }

    public List<Guid> LegalEntityIds { get; private set; } = [];
    public List<Guid> RegionIds { get; private set; } = [];
    public List<string> CountryCodes { get; private set; } = [];

    public void SetAppliesTo(IEnumerable<Guid>? legalEntities, IEnumerable<Guid>? regions, IEnumerable<string>? countries)
    {
        LegalEntityIds = legalEntities?.Distinct().ToList() ?? [];
        RegionIds = regions?.Distinct().ToList() ?? [];
        CountryCodes = AppliesTo.Countries(countries);
    }

    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public string? Description { get; private set; }
    /// <summary>Every employee's job record must carry a value.</summary>
    public bool IsRequired { get; private set; }
    /// <summary>Payroll journal lines carry this dimension's value.</summary>
    public bool InJournal { get; private set; } = true;
    public int Order { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static Dimension Create(Guid tenantId, string code, LocalizedText name, string? description, bool isRequired, bool inJournal, int order) => new()
    {
        TenantId = tenantId,
        Code = Guard.NotEmpty(code, nameof(code), 30).ToUpperInvariant(),
        Name = Guard.NotNull(name, nameof(name)),
        Description = description,
        IsRequired = isRequired,
        InJournal = inJournal,
        Order = order
    };

    public void Update(LocalizedText name, string? description, bool isRequired, bool inJournal, int order, bool isActive)
    {
        Name = Guard.NotNull(name, nameof(name));
        Description = description;
        IsRequired = isRequired;
        InJournal = inJournal;
        Order = order;
        IsActive = isActive;
    }
}

public sealed class DimensionValue : TenantEntity, IAggregateRoot, IAppliesTo
{
    private DimensionValue() { }

    public List<Guid> LegalEntityIds { get; private set; } = [];
    public List<Guid> RegionIds { get; private set; } = [];
    public List<string> CountryCodes { get; private set; } = [];

    public void SetAppliesTo(IEnumerable<Guid>? legalEntities, IEnumerable<Guid>? regions, IEnumerable<string>? countries)
    {
        LegalEntityIds = legalEntities?.Distinct().ToList() ?? [];
        RegionIds = regions?.Distinct().ToList() ?? [];
        CountryCodes = AppliesTo.Countries(countries);
    }

    public Guid DimensionId { get; private set; }
    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public Guid? ParentId { get; private set; }
    /// <summary>Value used when posting to finance (e.g. the ERP's segment code); defaults to <see cref="Code"/>.</summary>
    public string? ExternalCode { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static DimensionValue Create(Guid tenantId, Guid dimensionId, string code, LocalizedText name, Guid? parentId, string? externalCode) => new()
    {
        TenantId = tenantId,
        DimensionId = dimensionId,
        Code = Guard.NotEmpty(code, nameof(code), 50).ToUpperInvariant(),
        Name = Guard.NotNull(name, nameof(name)),
        ParentId = parentId,
        ExternalCode = externalCode
    };

    public void Update(LocalizedText name, Guid? parentId, string? externalCode, bool isActive)
    {
        Rule.Ensure(parentId != Id, "hierarchy_cycle", "A value cannot be its own parent.");
        Name = Guard.NotNull(name, nameof(name));
        ParentId = parentId;
        ExternalCode = externalCode;
        IsActive = isActive;
    }
}

/// <summary>A geographic grouping of countries (GCC, Europe, APAC…), nestable (EMEA → Europe → DACH).</summary>
public sealed class Region : TenantEntity, IAggregateRoot
{
    private Region() { }

    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public Guid? ParentId { get; private set; }
    public List<string> CountryCodes { get; private set; } = [];
    public bool IsActive { get; private set; } = true;

    public static Region Create(Guid tenantId, string code, LocalizedText name, Guid? parentId, IEnumerable<string> countries) => new()
    {
        TenantId = tenantId,
        Code = Guard.NotEmpty(code, nameof(code), 30).ToUpperInvariant(),
        Name = Guard.NotNull(name, nameof(name)),
        ParentId = parentId,
        CountryCodes = Normalize(countries)
    };

    public void Update(LocalizedText name, Guid? parentId, IEnumerable<string> countries, bool isActive)
    {
        Rule.Ensure(parentId != Id, "hierarchy_cycle", "A region cannot be its own parent.");
        Name = Guard.NotNull(name, nameof(name));
        ParentId = parentId;
        CountryCodes = Normalize(countries);
        IsActive = isActive;
    }

    private static List<string> Normalize(IEnumerable<string> countries) =>
        countries.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim().ToUpperInvariant()).Distinct().OrderBy(c => c).ToList();
}

/// <summary>Walks parent links of a hierarchy kept in memory (departments, legal entities, regions, dimension values).</summary>
public static class Hierarchy
{
    /// <summary>The roots and every node below them.</summary>
    public static HashSet<Guid> Subtree(IEnumerable<Guid> roots, IReadOnlyDictionary<Guid, Guid?> parents)
    {
        var children = parents.Where(p => p.Value is not null).ToLookup(p => p.Value!.Value, p => p.Key);
        var result = new HashSet<Guid>();
        var stack = new Stack<Guid>(roots);
        while (stack.Count > 0)
        {
            var id = stack.Pop();
            if (!result.Add(id)) continue;
            foreach (var c in children[id]) stack.Push(c);
        }
        return result;
    }

    /// <summary>The node and its ancestors, nearest first.</summary>
    public static List<Guid> Ancestry(Guid id, IReadOnlyDictionary<Guid, Guid?> parents)
    {
        var result = new List<Guid>();
        Guid? current = id;
        while (current is { } c && !result.Contains(c) && result.Count < 100)
        {
            result.Add(c);
            current = parents.GetValueOrDefault(c);
        }
        return result;
    }

    /// <summary>Throws when making <paramref name="parentId"/> the parent of <paramref name="id"/> would create a loop.</summary>
    public static void EnsureNoCycle(Guid id, Guid? parentId, IReadOnlyDictionary<Guid, Guid?> parents)
    {
        if (parentId is null) return;
        if (Ancestry(parentId.Value, parents).Contains(id))
            throw new DomainException("The hierarchy cannot contain a loop.", "hierarchy_cycle");
    }
}
