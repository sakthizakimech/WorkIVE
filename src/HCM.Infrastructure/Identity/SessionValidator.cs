using System.Security.Claims;
using HCM.Application.Common.Abstractions;
using HCM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HCM.Infrastructure.Identity;

/// <summary>
/// Rejects access tokens issued before a security-relevant change (password reset, deactivation, session revocation, role change):
/// the token's "sv" claim must match the user's current SecurityVersion and the user must still be active.
/// </summary>
public sealed class SessionValidator(HcmDbContext db, ICacheService cache)
{
    private sealed record State(bool Active, int Version);

    public async Task<bool> IsValidAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        if (principal.FindFirst(HcmClaims.ApiKey) is not null) return true;
        if (!Guid.TryParse(principal.FindFirst(HcmClaims.UserId)?.Value, out var userId)) return false;
        if (principal.FindFirst(HcmClaims.Purpose) is not null) return false; // challenge tokens are not access tokens
        if (!int.TryParse(principal.FindFirst(HcmClaims.SecurityVersion)?.Value, out var version)) return false;
        var state = await cache.GetOrCreateAsync($"user:sv:{userId}", async c =>
            await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new State(u.IsActive, u.SecurityVersion)).FirstOrDefaultAsync(c) ?? new State(false, -1),
            TimeSpan.FromMinutes(2), ct);
        return state.Active && state.Version == version;
    }
}
