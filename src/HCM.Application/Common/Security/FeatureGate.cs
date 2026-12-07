using HCM.Application.Common.Abstractions;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Common.Security;

public sealed record PlanEntitlements(string PlanCode, string PlanName, PlanTier Tier, IReadOnlyList<string> Modules, IReadOnlyList<string> Features,
    int MaxEmployees, int MaxUsers, int StorageGb, SubscriptionStatus Status, DateTime? TrialEndsAt);

/// <summary>Plan-based gating: modules, features and limits.</summary>
public interface IFeatureGate
{
    Task<PlanEntitlements?> GetEntitlementsAsync(CancellationToken ct);
    Task<bool> IsModuleEnabledAsync(string module, CancellationToken ct);
    Task<bool> IsFeatureEnabledAsync(string feature, CancellationToken ct);
    Task EnsureEmployeeCapacityAsync(int additional, CancellationToken ct);
    Task EnsureUserCapacityAsync(int additional, CancellationToken ct);
    Task EnsureStorageAsync(long additionalBytes, CancellationToken ct);
}

public sealed class FeatureGate(ITenantContext tenant, IReadStore db, ICacheService cache, IUserDirectory users) : IFeatureGate
{
    public async Task<PlanEntitlements?> GetEntitlementsAsync(CancellationToken ct)
    {
        if (tenant.TenantId is not { } tenantId) return null;
        return await cache.GetOrCreateAsync($"t:{tenantId}:plan", async c =>
        {
            var sub = await db.Query<Subscription>().Where(s => s.TenantId == tenantId && s.Status != SubscriptionStatus.Cancelled && s.Status != SubscriptionStatus.Expired)
                .OrderByDescending(s => s.CreatedAt).FirstOrDefaultAsync(c);
            if (sub is null) return null!;
            var plan = await db.Query<Plan>().FirstAsync(p => p.Id == sub.PlanId, c);
            return new PlanEntitlements(plan.Code, plan.Name, plan.Tier, plan.Modules, plan.Features, plan.MaxEmployees, plan.MaxUsers, plan.StorageGb, sub.Status, sub.TrialEndsAt);
        }, TimeSpan.FromMinutes(5), ct);
    }

    public async Task<bool> IsModuleEnabledAsync(string module, CancellationToken ct)
    {
        if (module == Modules.Core) return true;
        var e = await GetEntitlementsAsync(ct);
        return e is not null && e.Modules.Contains(module, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<bool> IsFeatureEnabledAsync(string feature, CancellationToken ct)
    {
        var e = await GetEntitlementsAsync(ct);
        return e is not null && e.Features.Contains(feature, StringComparer.OrdinalIgnoreCase);
    }

    public async Task EnsureEmployeeCapacityAsync(int additional, CancellationToken ct)
    {
        var e = await GetEntitlementsAsync(ct) ?? throw new ForbiddenException("No active subscription.");
        if (e.MaxEmployees <= 0) return;
        var count = await db.Query<Employee>().CountAsync(x => x.Status != EmploymentStatus.Terminated, ct);
        if (count + additional > e.MaxEmployees)
            throw new DomainException($"Your {e.PlanName} plan allows {e.MaxEmployees} active employees. Upgrade to add more.", "plan_limit_employees");
    }

    public async Task EnsureUserCapacityAsync(int additional, CancellationToken ct)
    {
        var e = await GetEntitlementsAsync(ct) ?? throw new ForbiddenException("No active subscription.");
        if (e.MaxUsers <= 0) return;
        var count = await users.CountActiveUsersAsync(ct);
        if (count + additional > e.MaxUsers)
            throw new DomainException($"Your {e.PlanName} plan allows {e.MaxUsers} users. Upgrade to add more.", "plan_limit_users");
    }

    public async Task EnsureStorageAsync(long additionalBytes, CancellationToken ct)
    {
        var e = await GetEntitlementsAsync(ct) ?? throw new ForbiddenException("No active subscription.");
        if (e.StorageGb <= 0) return;
        var tenantId = tenant.RequireTenantId();
        var used = await db.Query<Tenant>().Where(t => t.Id == tenantId).Select(t => t.StorageUsedBytes).FirstAsync(ct);
        if (used + additionalBytes > e.StorageGb * 1024L * 1024L * 1024L)
            throw new DomainException($"Storage limit of {e.StorageGb} GB reached.", "plan_limit_storage");
    }
}
