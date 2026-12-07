using Microsoft.AspNetCore.Identity;

namespace HCM.Infrastructure.Identity;

/// <summary>
/// Login account. Users are tenant-scoped: the same e-mail may exist once per tenant (UserName = "{tenantId:N}|{email}").
/// Platform administrators have no tenant.
/// </summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public Guid? TenantId { get; set; }
    public string DisplayName { get; set; } = default!;
    public Guid? EmployeeId { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsTenantAdmin { get; set; }
    public bool IsPlatformAdmin { get; set; }
    public string Culture { get; set; } = "en";
    public string TimeZone { get; set; } = "UTC";
    public bool MustChangePassword { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime? PasswordChangedAt { get; set; }
    /// <summary>Bumped to invalidate every issued access token (logout everywhere, deactivation).</summary>
    public int SecurityVersion { get; set; }

    public static string UserNameFor(Guid? tenantId, string email) =>
        $"{(tenantId?.ToString("N") ?? "platform")}|{email.Trim().ToLowerInvariant()}";
}

/// <summary>Rotating refresh token (only its SHA-256 hash is stored).</summary>
public sealed class RefreshToken
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public string TokenHash { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public string? CreatedByIp { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? ReplacedByHash { get; set; }
    /// <summary>Tokens created from one login share a family; reuse of a rotated token revokes the family.</summary>
    public Guid FamilyId { get; set; }
    public bool IsActive(DateTime now) => RevokedAt is null && ExpiresAt > now;
}
