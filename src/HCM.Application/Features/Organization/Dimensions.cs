using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Organization;

public sealed record DimensionValueDto(Guid Id, Guid DimensionId, string Code, LocalizedText Name, Guid? ParentId, string? ExternalCode, bool IsActive, int EmployeeCount);
public sealed record DimensionDto(Guid Id, string Code, LocalizedText Name, string? Description, bool IsRequired, bool InJournal, int Order, bool IsActive,
    IReadOnlyList<DimensionValueDto> Values);
public sealed record RegionDto(Guid Id, string Code, LocalizedText Name, Guid? ParentId, List<string> CountryCodes, bool IsActive);

/// <summary>Checks dimension values given for a job record: each value is active and belongs to its dimension; required dimensions are present.</summary>
public static class DimensionRules
{
    public static async Task<IReadOnlyDictionary<Guid, Guid>> ValidateAsync(IReadStore db, IReadOnlyDictionary<Guid, Guid>? input, bool enforceRequired, CancellationToken ct)
    {
        var given = input ?? new Dictionary<Guid, Guid>();
        var dimensions = await db.Query<Dimension>().Where(d => d.IsActive).ToListAsync(ct);
        var valueIds = given.Values.ToList();
        var values = await db.Query<DimensionValue>().Where(v => valueIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
        foreach (var (dimensionId, valueId) in given)
        {
            var dimension = dimensions.FirstOrDefault(d => d.Id == dimensionId) ?? throw new DomainException("Unknown or inactive dimension.", "invalid_dimension");
            if (!values.TryGetValue(valueId, out var value) || value.DimensionId != dimensionId || !value.IsActive)
                throw new DomainException($"{dimension.Name.Resolve("en")}: choose an active value of this dimension.", "invalid_dimension_value");
        }
        if (enforceRequired)
        {
            var missing = dimensions.Where(d => d.IsRequired && !given.ContainsKey(d.Id)).Select(d => d.Name.Resolve("en")).ToList();
            if (missing.Count > 0) throw new DomainException($"Required: {string.Join(", ", missing)}.", "dimension_required");
        }
        return given;
    }
}

// ======================= Dimensions =======================
[RequirePermission(Permissions.Organization.View)]
public sealed record ListDimensionsQuery(bool IncludeInactive = false) : IQuery<IReadOnlyList<DimensionDto>>;

internal sealed class ListDimensionsHandler(IReadStore db) : IRequestHandler<ListDimensionsQuery, IReadOnlyList<DimensionDto>>
{
    public async Task<IReadOnlyList<DimensionDto>> Handle(ListDimensionsQuery q, CancellationToken ct)
    {
        var dims = await db.Query<Dimension>().Where(d => q.IncludeInactive || d.IsActive).OrderBy(d => d.Order).ThenBy(d => d.Code).ToListAsync(ct);
        var ids = dims.Select(d => d.Id).ToList();
        var values = await db.Query<DimensionValue>().Where(v => ids.Contains(v.DimensionId) && (q.IncludeInactive || v.IsActive)).OrderBy(v => v.Code).ToListAsync(ct);
        var counts = await (from x in db.Query<EmployeeDimensionValue>()
                            join e in db.Query<Employee>() on x.EmployeeId equals e.Id
                            where e.Status != EmploymentStatus.Terminated && ids.Contains(x.DimensionId)
                            group x by x.DimensionValueId into g
                            select new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return dims.Select(d => new DimensionDto(d.Id, d.Code, d.Name, d.Description, d.IsRequired, d.InJournal, d.Order, d.IsActive,
            values.Where(v => v.DimensionId == d.Id).Select(v => new DimensionValueDto(v.Id, v.DimensionId, v.Code, v.Name, v.ParentId, v.ExternalCode, v.IsActive,
                counts.GetValueOrDefault(v.Id))).ToList())).ToList();
    }
}

[RequirePermission(Permissions.Organization.View)]
public sealed record ListDimensionValuesQuery(Guid? DimensionId = null) : IQuery<IReadOnlyList<DimensionValueRowDto>>;
public sealed record DimensionValueRowDto(Guid Id, Guid DimensionId, string DimensionCode, LocalizedText DimensionName, string Code, LocalizedText Name, Guid? ParentId,
    string? ExternalCode, bool IsActive, int EmployeeCount);

internal sealed class ListDimensionValuesHandler(ISender sender) : IRequestHandler<ListDimensionValuesQuery, IReadOnlyList<DimensionValueRowDto>>
{
    public async Task<IReadOnlyList<DimensionValueRowDto>> Handle(ListDimensionValuesQuery q, CancellationToken ct) =>
        (await sender.Send(new ListDimensionsQuery(true), ct)).Where(d => q.DimensionId is null || d.Id == q.DimensionId)
            .SelectMany(d => d.Values.Select(v => new DimensionValueRowDto(v.Id, d.Id, d.Code, d.Name, v.Code, v.Name, v.ParentId, v.ExternalCode, v.IsActive, v.EmployeeCount))).ToList();
}

[RequirePermission(Permissions.Organization.Manage), TenantWide]
public sealed record SaveDimensionCommand(Guid? Id, string Code, LocalizedText Name, string? Description, bool IsRequired, bool InJournal, int Order, bool IsActive = true) : ICommand<Guid>;

public sealed class SaveDimensionValidator : AbstractValidator<SaveDimensionCommand>
{
    public SaveDimensionValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30).Matches("^[A-Za-z][A-Za-z0-9_]*$");
        RuleFor(x => x.Name).Must(n => n is not null && n.ContainsKey("en")).WithMessage("An English name is required.");
    }
}

internal sealed class SaveDimensionHandler(IRepository<Dimension> repo, ITenantContext tenant) : IRequestHandler<SaveDimensionCommand, Guid>
{
    public async Task<Guid> Handle(SaveDimensionCommand c, CancellationToken ct)
    {
        if (c.Id is null)
        {
            if (await repo.AnyAsync(d => d.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Dimension '{c.Code}' already exists.");
            var d = Dimension.Create(tenant.RequireTenantId(), c.Code, c.Name, c.Description, c.IsRequired, c.InJournal, c.Order);
            await repo.AddAsync(d, ct);
            return d.Id;
        }
        var e = await repo.GetRequiredAsync(c.Id.Value, ct);
        e.Update(c.Name, c.Description, c.IsRequired, c.InJournal, c.Order, c.IsActive);
        return e.Id;
    }
}

[RequirePermission(Permissions.Organization.Manage), TenantWide]
public sealed record SaveDimensionValueCommand(Guid? Id, Guid DimensionId, string Code, LocalizedText Name, Guid? ParentId, string? ExternalCode, bool IsActive = true) : ICommand<Guid>;

public sealed class SaveDimensionValueValidator : AbstractValidator<SaveDimensionValueCommand>
{
    public SaveDimensionValueValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Name).Must(n => n is not null && n.ContainsKey("en")).WithMessage("An English name is required.");
    }
}

internal sealed class SaveDimensionValueHandler(IRepository<DimensionValue> repo, IReadStore db, ITenantContext tenant) : IRequestHandler<SaveDimensionValueCommand, Guid>
{
    public async Task<Guid> Handle(SaveDimensionValueCommand c, CancellationToken ct)
    {
        if (!await db.Query<Dimension>().AnyAsync(d => d.Id == c.DimensionId, ct)) throw new NotFoundException("Dimension", c.DimensionId);
        if (c.ParentId is not null && !await db.Query<DimensionValue>().AnyAsync(v => v.Id == c.ParentId && v.DimensionId == c.DimensionId, ct))
            throw new DomainException("The parent must be a value of the same dimension.", "invalid_parent");
        if (c.Id is null)
        {
            if (await repo.AnyAsync(v => v.DimensionId == c.DimensionId && v.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Value '{c.Code}' already exists.");
            var v = DimensionValue.Create(tenant.RequireTenantId(), c.DimensionId, c.Code, c.Name, c.ParentId, c.ExternalCode);
            await repo.AddAsync(v, ct);
            return v.Id;
        }
        var parents = await db.Query<DimensionValue>().Where(v => v.DimensionId == c.DimensionId).ToDictionaryAsync(v => v.Id, v => v.ParentId, ct);
        Hierarchy.EnsureNoCycle(c.Id.Value, c.ParentId, parents);
        var e = await repo.GetRequiredAsync(c.Id.Value, ct);
        e.Update(c.Name, c.ParentId, c.ExternalCode, c.IsActive);
        return e.Id;
    }
}

public enum DimensionItemType { Dimension, Value, Region }

[RequirePermission(Permissions.Organization.Manage), TenantWide]
public sealed record DeleteDimensionItemCommand(DimensionItemType Type, Guid Id) : ICommand;

internal sealed class DeleteDimensionItemHandler(IRepository<Dimension> dims, IRepository<DimensionValue> values, IRepository<Region> regions, IReadStore db)
    : IRequestHandler<DeleteDimensionItemCommand>
{
    public async Task Handle(DeleteDimensionItemCommand c, CancellationToken ct)
    {
        var inUse = c.Type switch
        {
            DimensionItemType.Dimension => await db.Query<DimensionValue>().AnyAsync(v => v.DimensionId == c.Id, ct),
            DimensionItemType.Value => await db.Query<EmployeeDimensionValue>().AnyAsync(x => x.DimensionValueId == c.Id, ct)
                                       || await db.Query<DimensionValue>().AnyAsync(v => v.ParentId == c.Id, ct),
            DimensionItemType.Region => await db.Query<Region>().AnyAsync(r => r.ParentId == c.Id, ct),
            _ => false
        };
        if (inUse) throw new ConflictException("This item is in use and cannot be deleted. Deactivate it instead.");
        switch (c.Type)
        {
            case DimensionItemType.Dimension: dims.Remove(await dims.GetRequiredAsync(c.Id, ct)); break;
            case DimensionItemType.Value: values.Remove(await values.GetRequiredAsync(c.Id, ct)); break;
            case DimensionItemType.Region: regions.Remove(await regions.GetRequiredAsync(c.Id, ct)); break;
        }
    }
}

// ======================= Regions =======================
[RequirePermission(Permissions.Organization.View)]
public sealed record ListRegionsQuery : IQuery<IReadOnlyList<RegionDto>>;

internal sealed class ListRegionsHandler(IReadStore db) : IRequestHandler<ListRegionsQuery, IReadOnlyList<RegionDto>>
{
    public async Task<IReadOnlyList<RegionDto>> Handle(ListRegionsQuery q, CancellationToken ct) =>
        (await db.Query<Region>().OrderBy(r => r.Code).ToListAsync(ct)).Select(r => new RegionDto(r.Id, r.Code, r.Name, r.ParentId, r.CountryCodes, r.IsActive)).ToList();
}

[RequirePermission(Permissions.Organization.Manage), TenantWide]
public sealed record SaveRegionCommand(Guid? Id, string Code, LocalizedText Name, Guid? ParentId, List<string> CountryCodes, bool IsActive = true) : ICommand<Guid>;

public sealed class SaveRegionValidator : AbstractValidator<SaveRegionCommand>
{
    public SaveRegionValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Name).Must(n => n is not null && n.ContainsKey("en")).WithMessage("An English name is required.");
        RuleForEach(x => x.CountryCodes).Length(2);
    }
}

internal sealed class SaveRegionHandler(IRepository<Region> repo, IReadStore db, ITenantContext tenant) : IRequestHandler<SaveRegionCommand, Guid>
{
    public async Task<Guid> Handle(SaveRegionCommand c, CancellationToken ct)
    {
        if (c.ParentId is not null && !await db.Query<Region>().AnyAsync(r => r.Id == c.ParentId, ct)) throw new NotFoundException("Region", c.ParentId);
        if (c.Id is null)
        {
            if (await repo.AnyAsync(r => r.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Region '{c.Code}' already exists.");
            var r = Region.Create(tenant.RequireTenantId(), c.Code, c.Name, c.ParentId, c.CountryCodes);
            await repo.AddAsync(r, ct);
            return r.Id;
        }
        var parents = await db.Query<Region>().ToDictionaryAsync(r => r.Id, r => r.ParentId, ct);
        Hierarchy.EnsureNoCycle(c.Id.Value, c.ParentId, parents);
        var e = await repo.GetRequiredAsync(c.Id.Value, ct);
        e.Update(c.Name, c.ParentId, c.CountryCodes, c.IsActive);
        return e.Id;
    }
}

/// <summary>Countries of a region and all regions below it.</summary>
public static class Regions
{
    public static async Task<HashSet<string>> CountriesAsync(IReadStore db, IEnumerable<Guid> regionIds, CancellationToken ct)
    {
        var all = await db.Query<Region>().Where(r => r.IsActive).ToListAsync(ct);
        var ids = Hierarchy.Subtree(regionIds, all.ToDictionary(r => r.Id, r => r.ParentId));
        return all.Where(r => ids.Contains(r.Id)).SelectMany(r => r.CountryCodes).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
