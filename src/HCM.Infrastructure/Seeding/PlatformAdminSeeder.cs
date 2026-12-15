using HCM.Application.Common.Abstractions;
using HCM.Infrastructure.Identity;
using HCM.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace HCM.Infrastructure.Seeding;

/// <summary>
/// Creates the first platform (super) administrator from Platform:AdminEmail and Platform:AdminPassword when both are set
/// and no tenant-less user with that e-mail exists yet. Platform admins sign in without a tenant.
/// The user must change the password at first sign-in. Remove the password from configuration once the account exists.
/// </summary>
public sealed class PlatformAdminSeeder(HcmDbContext db, UserManager<AppUser> users, IConfiguration configuration, IClock clock, ILogger<PlatformAdminSeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct)
    {
        var email = configuration["Platform:AdminEmail"]?.Trim();
        var password = configuration["Platform:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password)) return;

        var normalized = users.NormalizeEmail(email);
        if (await db.Users.AnyAsync(u => u.TenantId == null && u.NormalizedEmail == normalized, ct)) return;

        var user = new AppUser
        {
            Id = Guid.CreateVersion7(), TenantId = null, UserName = AppUser.UserNameFor(null, email), Email = email, EmailConfirmed = true,
            DisplayName = configuration["Platform:AdminName"] is { Length: > 0 } name ? name : "Platform administrator",
            Culture = "en", IsPlatformAdmin = true, CreatedAt = clock.UtcNow, LockoutEnabled = true,
            MustChangePassword = true, PasswordChangedAt = clock.UtcNow
        };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
            throw new InvalidOperationException("Platform admin could not be created: " + string.Join("; ", result.Errors.Select(e => e.Description)));
        logger.LogInformation("Platform administrator created");
    }
}
