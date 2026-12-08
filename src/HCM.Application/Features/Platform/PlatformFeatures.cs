using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Features.Tenancy;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Tenancy;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Platform;

// Super-admin console: tenants, plans and SaaS metrics. Every request here is platform-admin only and reads across tenants.

public sealed record PlatformTenantDto(Guid Id, string Name, string Subdomain, TenantStatus Status, string? Country, string? PlanCode, SubscriptionStatus? SubscriptionStatus,
    BillingCycle? Cycle, string? Currency, decimal Mrr, int Employees, long StorageUsedBytes, DateTime? TrialEndsAt, DateTime CreatedAt, string? SuspensionReason);

[RequirePlatformAdmin, AllowWithoutTenant]
public sealed record ListPlatformTenantsQuery(string? Search, TenantStatus? Status, string? PlanCode, int Page = 1, int PageSize = 25) : IQuery<PagedResult<PlatformTenantDto>>;

internal sealed class ListPlatformTenantsHandler(IReadStore db) : IRequestHandler<ListPlatformTenantsQuery, PagedResult<PlatformTenantDto>>
{
    public async Task<PagedResult<PlatformTenantDto>> Handle(ListPlatformTenantsQuery q, CancellationToken ct)
    {
        var tenants = db.Query<Tenant>();
        if (!string.IsNullOrWhiteSpace(q.Search)) { var s = q.Search.Trim(); tenants = tenants.Where(t => t.Name.Contains(s) || t.Subdomain.Contains(s) || (t.ContactEmail != null && t.ContactEmail.Contains(s))); }
        if (q.Status is { } st) tenants = tenants.Where(t => t.Status == st);
        if (!string.IsNullOrWhiteSpace(q.PlanCode))
        {
            var planIds = db.Query<Plan>().Where(p => p.Code == q.PlanCode.ToLower()).Select(p => p.Id);
            var tenantIds = db.QueryAllTenants<Subscription>().Where(s => planIds.Contains(s.PlanId) && s.Status != Domain.Tenancy.SubscriptionStatus.Cancelled && s.Status != Domain.Tenancy.SubscriptionStatus.Expired).Select(s => s.TenantId);
            tenants = tenants.Where(t => tenantIds.Contains(t.Id));
        }
        var total = await tenants.CountAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 100);
        var page = await tenants.OrderByDescending(t => t.CreatedAt).Skip((Math.Max(q.Page, 1) - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<PlatformTenantDto>(await PlatformMapping.MapAsync(db, page, ct), total, Math.Max(q.Page, 1), size);
    }
}

internal static class PlatformMapping
{
    public static async Task<IReadOnlyList<PlatformTenantDto>> MapAsync(IReadStore db, IReadOnlyList<Tenant> tenants, CancellationToken ct)
    {
        var ids = tenants.Select(t => t.Id).ToList();
        var subs = (await db.QueryAllTenants<Subscription>().Where(s => ids.Contains(s.TenantId)).ToListAsync(ct))
            .GroupBy(s => s.TenantId).ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.CreatedAt).First());
        var plans = await db.Query<Plan>().ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        var employees = await db.QueryAllTenants<Employee>().Where(e => ids.Contains(e.TenantId) && e.Status != EmploymentStatus.Terminated)
            .GroupBy(e => e.TenantId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return tenants.Select(t =>
        {
            subs.TryGetValue(t.Id, out var s);
            var mrr = s is { Status: Domain.Tenancy.SubscriptionStatus.Active or Domain.Tenancy.SubscriptionStatus.PastDue } ? s.MonthlyRecurringRevenue : 0m;
            return new PlatformTenantDto(t.Id, t.Name, t.Subdomain, t.Status, t.PrimaryCountryCode, s is null ? null : plans.GetValueOrDefault(s.PlanId), s?.Status, s?.BillingCycle,
                s?.Currency, Math.Round(mrr, 2), employees.GetValueOrDefault(t.Id), t.StorageUsedBytes, s?.TrialEndsAt, t.CreatedAt, t.SuspensionReason);
        }).ToList();
    }
}

[RequirePlatformAdmin, AllowWithoutTenant]
public sealed record GetPlatformTenantQuery(Guid TenantId) : IQuery<PlatformTenantDetailDto>;

public sealed record PlatformTenantDetailDto(PlatformTenantDto Tenant, string? ContactEmail, string DefaultCulture, string DefaultTimeZone, string BaseCurrency, int OnboardingStep,
    bool DedicatedDatabase, IReadOnlyList<InvoiceDto> Invoices);

internal sealed class GetPlatformTenantHandler(IReadStore db) : IRequestHandler<GetPlatformTenantQuery, PlatformTenantDetailDto>
{
    public async Task<PlatformTenantDetailDto> Handle(GetPlatformTenantQuery q, CancellationToken ct)
    {
        var t = await db.Query<Tenant>().FirstOrDefaultAsync(x => x.Id == q.TenantId, ct) ?? throw new NotFoundException("Tenant", q.TenantId);
        var dto = (await PlatformMapping.MapAsync(db, [t], ct))[0];
        var invoices = await db.QueryAllTenants<Invoice>().Include(i => i.Lines).Where(i => i.TenantId == t.Id && i.Status != InvoiceStatus.Draft)
            .OrderByDescending(i => i.IssuedAt).Take(36).ToListAsync(ct);
        return new PlatformTenantDetailDto(dto, t.ContactEmail, t.DefaultCulture, t.DefaultTimeZone, t.BaseCurrency, t.OnboardingStep, t.ConnectionString is not null,
            invoices.Select(BillingRules.ToDto).ToList());
    }
}

public enum TenantAdminAction { Suspend = 0, Reactivate = 1, Cancel = 2, ExtendTrial = 3 }

[RequirePlatformAdmin, AllowWithoutTenant]
public sealed record PlatformTenantActionCommand(Guid TenantId, TenantAdminAction Action, string? Reason, int? Days) : ICommand;

public sealed class PlatformTenantActionValidator : AbstractValidator<PlatformTenantActionCommand>
{
    public PlatformTenantActionValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500).When(x => x.Action is TenantAdminAction.Suspend or TenantAdminAction.Cancel);
        RuleFor(x => x.Days).NotNull().InclusiveBetween(1, 90).When(x => x.Action == TenantAdminAction.ExtendTrial);
    }
}

internal sealed class PlatformTenantActionHandler(IRepository<Tenant> tenants, IRepository<Subscription> subs, IReadStore db, ITenantContext tenantContext, ICacheService cache, IClock clock)
    : IRequestHandler<PlatformTenantActionCommand>
{
    public async Task Handle(PlatformTenantActionCommand c, CancellationToken ct)
    {
        var t = await tenants.GetRequiredAsync(c.TenantId, ct);
        var now = clock.UtcNow;
        using (tenantContext.BeginScope(t.Id))
        {
            var subId = await db.Query<Subscription>().OrderByDescending(s => s.CreatedAt).Select(s => s.Id).FirstOrDefaultAsync(ct);
            var sub = subId == Guid.Empty ? null : await subs.GetRequiredAsync(subId, ct);
            switch (c.Action)
            {
                case TenantAdminAction.Suspend:
                    t.Suspend(c.Reason!, now);
                    break;
                case TenantAdminAction.Reactivate:
                    if (t.Status == TenantStatus.Cancelled) throw new DomainException("Cancelled tenants must sign up again.", "tenant_cancelled");
                    if (sub is { Status: Domain.Tenancy.SubscriptionStatus.Active }) t.Activate();
                    else if (sub is { Status: Domain.Tenancy.SubscriptionStatus.Trialing }) { t.Activate(); t.StartTrial(); }
                    else t.Activate();
                    break;
                case TenantAdminAction.Cancel:
                    sub?.Cancel(false, now);
                    t.Cancel();
                    break;
                case TenantAdminAction.ExtendTrial:
                    if (sub is null) throw new NotFoundException("Subscription", t.Id);
                    sub.ExtendTrial(c.Days!.Value, now);
                    if (t.Status == TenantStatus.Suspended) { t.Activate(); t.StartTrial(); }
                    break;
            }
        }
        await cache.RemoveByPrefixAsync($"t:{t.Id}:", ct);
        await cache.RemoveAsync($"tenant:sub:{t.Subdomain}", ct);
        await cache.RemoveAsync($"tenant:id:{t.Id}", ct);
    }
}

// ---------- Plans ----------

[RequirePlatformAdmin, AllowWithoutTenant]
public sealed record ListPlansQuery : IQuery<IReadOnlyList<PlatformPlanDto>>;

public sealed record PlatformPlanDto(PublicPlanDto Plan, bool IsActive, bool IsPublic, int SortOrder, int ActiveSubscriptions);

internal sealed class ListPlansHandler(IReadStore db) : IRequestHandler<ListPlansQuery, IReadOnlyList<PlatformPlanDto>>
{
    public async Task<IReadOnlyList<PlatformPlanDto>> Handle(ListPlansQuery q, CancellationToken ct)
    {
        var plans = await db.Query<Plan>().Include(p => p.Prices).OrderBy(p => p.SortOrder).ToListAsync(ct);
        var counts = await db.QueryAllTenants<Subscription>().Where(s => s.Status == Domain.Tenancy.SubscriptionStatus.Active || s.Status == Domain.Tenancy.SubscriptionStatus.Trialing
                || s.Status == Domain.Tenancy.SubscriptionStatus.PastDue)
            .GroupBy(s => s.PlanId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return plans.Select(p => new PlatformPlanDto(PlanMapping.ToDto(p), p.IsActive, p.IsPublic, p.SortOrder, counts.GetValueOrDefault(p.Id))).ToList();
    }
}

[RequirePlatformAdmin, AllowWithoutTenant]
public sealed record SavePlanCommand(Guid? Id, string Code, string Name, PlanTier Tier, string? Description, int MaxEmployees, int MaxUsers, int StorageGb, int TrialDays,
    IReadOnlyList<string> Modules, IReadOnlyList<string> Features, IReadOnlyList<PlanPriceDto> Prices, bool IsActive, bool IsPublic, int SortOrder) : ICommand<Guid>;

public sealed class SavePlanValidator : AbstractValidator<SavePlanCommand>
{
    public SavePlanValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50).Matches("^[a-z0-9_-]+$");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.TrialDays).InclusiveBetween(0, 90);
        RuleFor(x => x.Modules).NotEmpty().Must(m => m.All(Modules.All.Contains)).WithMessage("Unknown module.");
        RuleFor(x => x.Prices).NotEmpty();
        RuleForEach(x => x.Prices).ChildRules(p =>
        {
            p.RuleFor(x => x.Currency).Length(3);
            p.RuleFor(x => x.MonthlyPerEmployee).GreaterThanOrEqualTo(0);
            p.RuleFor(x => x.AnnualPerEmployee).GreaterThanOrEqualTo(0);
        });
    }
}

internal sealed class SavePlanHandler(IRepository<Plan> plans, IReadStore db, ICacheService cache) : IRequestHandler<SavePlanCommand, Guid>
{
    public async Task<Guid> Handle(SavePlanCommand c, CancellationToken ct)
    {
        Plan plan;
        var modules = c.Modules.Append(Modules.Core).Distinct().ToList();
        if (c.Id is null)
        {
            if (await db.Query<Plan>().AnyAsync(p => p.Code == c.Code.ToLower(), ct)) throw new ConflictException($"Plan {c.Code} already exists.");
            plan = Plan.Create(c.Code, c.Name, c.Tier, c.MaxEmployees, c.MaxUsers, c.StorageGb, c.TrialDays, modules, c.Features, c.SortOrder, c.Description);
            await plans.AddAsync(plan, ct);
        }
        else
        {
            plan = await db.Query<Plan>().AsTracking().Include(p => p.Prices).FirstOrDefaultAsync(p => p.Id == c.Id, ct) ?? throw new NotFoundException("Plan", c.Id);
            plan.Update(c.Name, c.Description, c.MaxEmployees, c.MaxUsers, c.StorageGb, c.TrialDays, modules, c.Features, c.IsActive, c.IsPublic);
        }
        foreach (var p in c.Prices) plan.SetPrice(p.Currency.ToUpperInvariant(), p.MonthlyPerEmployee, p.AnnualPerEmployee);
        // Entitlements are cached per tenant; plan edits must reach every tenant on this plan.
        var tenantIds = await db.QueryAllTenants<Subscription>().Where(s => s.PlanId == plan.Id).Select(s => s.TenantId).Distinct().ToListAsync(ct);
        foreach (var id in tenantIds) await cache.RemoveAsync($"t:{id}:plan", ct);
        return plan.Id;
    }
}

// ---------- Metrics ----------

public sealed record CurrencyAmountDto(string Currency, decimal Amount);
public sealed record PlatformMetricsDto(int TotalTenants, int ActiveTenants, int TrialTenants, int PastDueTenants, int SuspendedTenants, int NewTenants30d, int ChurnedTenants30d,
    decimal TrialConversionRate, IReadOnlyList<CurrencyAmountDto> Mrr, IReadOnlyList<CurrencyAmountDto> Arr, IReadOnlyList<CurrencyAmountDto> Revenue30d,
    IReadOnlyList<PlanBreakdownDto> ByPlan, IReadOnlyList<SignupPointDto> Signups, int TotalEmployees);
public sealed record PlanBreakdownDto(string PlanCode, string PlanName, int Tenants, IReadOnlyList<CurrencyAmountDto> Mrr);
public sealed record SignupPointDto(string Month, int Signups, int Cancellations);

[RequirePlatformAdmin, AllowWithoutTenant]
public sealed record GetPlatformMetricsQuery : IQuery<PlatformMetricsDto>;

internal sealed class GetPlatformMetricsHandler(IReadStore db, IClock clock) : IRequestHandler<GetPlatformMetricsQuery, PlatformMetricsDto>
{
    public async Task<PlatformMetricsDto> Handle(GetPlatformMetricsQuery q, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var since30 = now.AddDays(-30);
        var tenants = await db.Query<Tenant>().Select(t => new { t.Id, t.Status, t.CreatedAt }).ToListAsync(ct);
        var subs = await db.QueryAllTenants<Subscription>().ToListAsync(ct);
        var latest = subs.GroupBy(s => s.TenantId).Select(g => g.OrderByDescending(s => s.CreatedAt).First()).ToList();
        var paying = latest.Where(s => s.Status is Domain.Tenancy.SubscriptionStatus.Active or Domain.Tenancy.SubscriptionStatus.PastDue).ToList();
        var plans = await db.Query<Plan>().ToDictionaryAsync(p => p.Id, ct);

        static IReadOnlyList<CurrencyAmountDto> ByCurrency<T>(IEnumerable<T> items, Func<T, string> currency, Func<T, decimal> amount) =>
            items.GroupBy(currency).Select(g => new CurrencyAmountDto(g.Key, Math.Round(g.Sum(amount), 2))).OrderByDescending(x => x.Amount).ToList();

        var mrr = ByCurrency(paying, s => s.Currency, s => s.MonthlyRecurringRevenue);
        var arr = mrr.Select(m => new CurrencyAmountDto(m.Currency, m.Amount * 12)).ToList();
        var revenue = ByCurrency(await db.QueryAllTenants<Invoice>().Where(i => i.Status == InvoiceStatus.Paid && i.PaidAt >= since30)
            .Select(i => new { i.Currency, i.Total }).ToListAsync(ct), i => i.Currency, i => i.Total);

        var everTrialed = subs.Where(s => s.TrialEndsAt != null || s.Status == Domain.Tenancy.SubscriptionStatus.Trialing).Select(s => s.TenantId).Distinct().ToList();
        var finishedTrials = everTrialed.Where(id => latest.FirstOrDefault(s => s.TenantId == id) is { Status: not Domain.Tenancy.SubscriptionStatus.Trialing }).ToList();
        var payingTenants = (await db.QueryAllTenants<Invoice>().Where(i => i.Status == InvoiceStatus.Paid && i.Total > 0).Select(i => i.TenantId).Distinct().ToListAsync(ct)).ToHashSet();
        var converted = finishedTrials.Count(payingTenants.Contains);
        var conversion = finishedTrials.Count == 0 ? 0 : Math.Round(converted * 100m / finishedTrials.Count, 1);

        var byPlan = latest.Where(s => s.Status is not Domain.Tenancy.SubscriptionStatus.Cancelled and not Domain.Tenancy.SubscriptionStatus.Expired)
            .GroupBy(s => s.PlanId)
            .Select(g => new PlanBreakdownDto(plans.TryGetValue(g.Key, out var p) ? p.Code : "?", p?.Name ?? "?", g.Count(),
                ByCurrency(g.Where(s => s.Status is Domain.Tenancy.SubscriptionStatus.Active or Domain.Tenancy.SubscriptionStatus.PastDue), s => s.Currency, s => s.MonthlyRecurringRevenue)))
            .OrderByDescending(x => x.Tenants).ToList();

        var months = Enumerable.Range(0, 12).Select(i => new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-11 + i)).ToList();
        var signups = months.Select(m => new SignupPointDto(m.ToString("yyyy-MM"),
            tenants.Count(t => t.CreatedAt >= m && t.CreatedAt < m.AddMonths(1)),
            subs.Count(s => s.CancelledAt >= m && s.CancelledAt < m.AddMonths(1)))).ToList();

        var employees = await db.QueryAllTenants<Employee>().CountAsync(e => e.Status != EmploymentStatus.Terminated, ct);
        return new PlatformMetricsDto(tenants.Count, tenants.Count(t => t.Status == TenantStatus.Active), tenants.Count(t => t.Status == TenantStatus.Trial),
            tenants.Count(t => t.Status == TenantStatus.PastDue), tenants.Count(t => t.Status == TenantStatus.Suspended), tenants.Count(t => t.CreatedAt >= since30),
            subs.Count(s => s.CancelledAt >= since30), conversion, mrr, arr, revenue, byPlan, signups, employees);
    }
}
