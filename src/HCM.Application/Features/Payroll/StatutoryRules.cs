using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Payroll;

/// <summary>Statutory parameters in force for a country (and company) on a date: the country's base JSON with dated sets layered on top.</summary>
public static class StatutoryParameters
{
    public static async Task<string> ForAsync(IReadStore db, string countryCode, Guid? legalEntityId, DateOnly date, CancellationToken ct)
    {
        var baseJson = await db.Query<Country>().Where(c => c.Code == countryCode).Select(c => c.StatutoryRulesJson).FirstOrDefaultAsync(ct);
        var sets = await db.Query<StatutoryRuleSet>().Where(s => s.CountryCode == countryCode && s.EffectiveFrom <= date).ToListAsync(ct);
        return StatutoryRuleSet.Resolve(baseJson, sets, countryCode, legalEntityId, date);
    }
}

public sealed record StatutoryRuleSetDto(Guid Id, string CountryCode, Guid? LegalEntityId, string? LegalEntityName, DateOnly EffectiveFrom, string Json, string? Notes);

[RequirePermission(Permissions.Payroll.View, Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll)]
public sealed record ListStatutoryRuleSetsQuery(string? CountryCode = null) : IQuery<IReadOnlyList<StatutoryRuleSetDto>>;

internal sealed class ListStatutoryRuleSetsHandler(IReadStore db) : IRequestHandler<ListStatutoryRuleSetsQuery, IReadOnlyList<StatutoryRuleSetDto>>
{
    public async Task<IReadOnlyList<StatutoryRuleSetDto>> Handle(ListStatutoryRuleSetsQuery q, CancellationToken ct)
    {
        var names = await db.Query<LegalEntity>().ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        var sets = db.Query<StatutoryRuleSet>();
        if (!string.IsNullOrWhiteSpace(q.CountryCode)) sets = sets.Where(s => s.CountryCode == q.CountryCode.ToUpper());
        return (await sets.ToListAsync(ct))
            .OrderBy(s => s.CountryCode).ThenBy(s => s.LegalEntityId is null ? "" : names.GetValueOrDefault(s.LegalEntityId.Value)).ThenByDescending(s => s.EffectiveFrom)
            .Select(s => new StatutoryRuleSetDto(s.Id, s.CountryCode, s.LegalEntityId, s.LegalEntityId is null ? null : names.GetValueOrDefault(s.LegalEntityId.Value),
                s.EffectiveFrom, s.Json, s.Notes)).ToList();
    }
}

/// <summary>The parameters a run, a settlement or a statement would use for a country or company on a date.</summary>
[RequirePermission(Permissions.Payroll.View, Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll)]
public sealed record ResolveStatutoryParametersQuery(string CountryCode, Guid? LegalEntityId, DateOnly Date) : IQuery<string>;

internal sealed class ResolveStatutoryParametersHandler(IReadStore db) : IRequestHandler<ResolveStatutoryParametersQuery, string>
{
    public Task<string> Handle(ResolveStatutoryParametersQuery q, CancellationToken ct) =>
        StatutoryParameters.ForAsync(db, q.CountryCode.ToUpperInvariant(), q.LegalEntityId, q.Date, ct);
}

[RequirePermission(Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll)]
public sealed record SaveStatutoryRuleSetCommand(Guid? Id, string CountryCode, Guid? LegalEntityId, DateOnly EffectiveFrom, string Json, string? Notes)
    : ICommand<Guid>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

public sealed class SaveStatutoryRuleSetValidator : AbstractValidator<SaveStatutoryRuleSetCommand>
{
    public SaveStatutoryRuleSetValidator()
    {
        RuleFor(x => x.CountryCode).NotEmpty().Length(2);
        RuleFor(x => x.Json).NotEmpty();
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

internal sealed class SaveStatutoryRuleSetHandler(IRepository<StatutoryRuleSet> repo, IReadStore db, ITenantContext tenant) : IRequestHandler<SaveStatutoryRuleSetCommand, Guid>
{
    public async Task<Guid> Handle(SaveStatutoryRuleSetCommand c, CancellationToken ct)
    {
        var country = c.CountryCode.ToUpperInvariant();
        if (c.LegalEntityId is { } le && !await db.Query<LegalEntity>().AnyAsync(l => l.Id == le && l.CountryCode == country, ct))
            throw new DomainException("The company is not in this country.", "company_country_mismatch");
        var same = await repo.FirstOrDefaultAsync(new AdHocSpecification<StatutoryRuleSet>(s =>
            s.CountryCode == country && s.LegalEntityId == c.LegalEntityId && s.EffectiveFrom == c.EffectiveFrom), ct);
        if (same is not null && same.Id != c.Id) throw new ConflictException("A set for this country, company and date already exists.");
        if (c.Id is { } id)
        {
            var s = await repo.GetRequiredAsync(id, ct);
            s.Update(c.EffectiveFrom, c.Json, c.Notes);
            return s.Id;
        }
        var set = StatutoryRuleSet.Create(tenant.RequireTenantId(), country, c.LegalEntityId, c.EffectiveFrom, c.Json, c.Notes);
        await repo.AddAsync(set, ct);
        return set.Id;
    }
}

[RequirePermission(Permissions.Payroll.ComponentManage), RequireModule(Modules.Payroll)]
public sealed record DeleteStatutoryRuleSetCommand(Guid Id) : ICommand;

internal sealed class DeleteStatutoryRuleSetHandler(IRepository<StatutoryRuleSet> repo, IAccessService access) : IRequestHandler<DeleteStatutoryRuleSetCommand>
{
    public async Task Handle(DeleteStatutoryRuleSetCommand c, CancellationToken ct)
    {
        var s = await repo.GetRequiredAsync(c.Id, ct);
        await access.EnsureLegalEntityAsync(s.LegalEntityId, [Permissions.Payroll.ComponentManage], ct);
        repo.Remove(s);
    }
}
