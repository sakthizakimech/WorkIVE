namespace HCM.Application.Common.Abstractions;

public sealed record CreatedUser(Guid UserId, string? TemporaryPassword);

/// <summary>Write operations on identity users (implemented with ASP.NET Core Identity).</summary>
public interface IIdentityService
{
    Task<CreatedUser> CreateUserAsync(Guid tenantId, string email, string displayName, Guid? employeeId, string culture, string? phone, bool isTenantAdmin, string? password, CancellationToken ct);
    Task SetActiveAsync(Guid userId, bool active, CancellationToken ct);
    Task LinkEmployeeAsync(Guid userId, Guid? employeeId, CancellationToken ct);
    Task UpdateProfileAsync(Guid userId, string displayName, string? phone, string culture, string timeZone, CancellationToken ct);
    Task<string> ResetPasswordAsync(Guid userId, CancellationToken ct);
    Task RevokeSessionsAsync(Guid userId, CancellationToken ct);
    Task SetTenantAdminAsync(Guid userId, bool isAdmin, CancellationToken ct);
    Task DeleteUserAsync(Guid userId, CancellationToken ct);
}

public sealed record UserListItem(Guid UserId, string Email, string DisplayName, Guid? EmployeeId, bool IsActive, bool IsTenantAdmin, bool MfaEnabled, bool IsLockedOut,
    DateTime? LastLoginAt, string Culture);

/// <summary>Administrative queries over identity users of the current tenant.</summary>
public interface IUserAdminService
{
    Task<Models.PagedResult<UserListItem>> SearchAsync(string? search, bool? active, int page, int pageSize, CancellationToken ct);
    Task<UserListItem?> GetAsync(Guid userId, CancellationToken ct);
    Task UnlockAsync(Guid userId, CancellationToken ct);
    Task ResetMfaAsync(Guid userId, CancellationToken ct);
    /// <summary>GDPR erasure of a login: deactivates it, revokes sessions and replaces name/email/phone with placeholders.</summary>
    Task DeactivateAndScrubAsync(Guid userId, CancellationToken ct);
}

public sealed record AuthTokens(string AccessToken, DateTime AccessTokenExpiresAt, string RefreshToken, DateTime RefreshTokenExpiresAt);

public sealed record LoginResult(bool Succeeded, AuthTokens? Tokens, bool RequiresMfa, string? MfaChallengeToken, bool MustChangePassword, string? Error,
    IReadOnlyList<TenantChoice>? Tenants = null);

public sealed record TenantChoice(Guid TenantId, string Name, string Subdomain);

public sealed record MfaSetup(string Secret, string OtpAuthUri);

/// <summary>Authentication flows (password, refresh rotation, TOTP MFA, password reset) implemented with ASP.NET Core Identity + JWT.</summary>
public interface IAuthService
{
    Task<LoginResult> LoginAsync(string? tenantSubdomain, string email, string password, string? ip, string? userAgent, CancellationToken ct);
    Task<LoginResult> VerifyMfaAsync(string challengeToken, string code, bool isRecoveryCode, string? ip, string? userAgent, CancellationToken ct);
    Task<LoginResult> RefreshAsync(string refreshToken, string? ip, CancellationToken ct);
    Task LogoutAsync(string refreshToken, CancellationToken ct);
    Task<AuthTokens> SwitchTenantAsync(Guid userId, Guid tenantId, CancellationToken ct);
    Task ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, CancellationToken ct);
    Task RequestPasswordResetAsync(string? tenantSubdomain, string email, CancellationToken ct);
    Task ResetPasswordAsync(string? tenantSubdomain, string email, string token, string newPassword, CancellationToken ct);
    Task<MfaSetup> BeginMfaSetupAsync(Guid userId, CancellationToken ct);
    Task<IReadOnlyList<string>> EnableMfaAsync(Guid userId, string code, CancellationToken ct);
    Task DisableMfaAsync(Guid userId, string password, CancellationToken ct);
    Task<LoginResult> ExternalLoginAsync(string provider, string idToken, string? tenantSubdomain, string? ip, string? userAgent, CancellationToken ct);
}
