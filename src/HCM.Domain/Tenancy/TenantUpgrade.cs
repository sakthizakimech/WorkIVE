using HCM.Domain.Common;

namespace HCM.Domain.Tenancy;

/// <summary>Records that a one-time upgrade (such as granting a new permission to a system group) was applied to a tenant.</summary>
public sealed class TenantUpgrade : TenantEntity
{
    private TenantUpgrade() { }
    public string Key { get; private set; } = default!;
    public static TenantUpgrade Applied(Guid tenantId, string key) => new() { TenantId = tenantId, Key = Guard.NotEmpty(key, nameof(key), 100) };
}
