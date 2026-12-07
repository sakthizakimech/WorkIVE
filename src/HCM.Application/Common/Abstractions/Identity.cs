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
