using HCM.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HCM.Infrastructure.Persistence;

internal static class IdentityModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<AppUser>(u =>
        {
            u.ToTable("Users");
            u.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            u.Property(x => x.Culture).HasMaxLength(10);
            u.Property(x => x.TimeZone).HasMaxLength(64);
            u.HasIndex(x => new { x.TenantId, x.NormalizedEmail });
            u.HasIndex(x => new { x.TenantId, x.EmployeeId });
        });
        b.Entity<IdentityRole<Guid>>().ToTable("Roles");
        b.Entity<IdentityUserRole<Guid>>().ToTable("UserRoles");
        b.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims");
        b.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins");
        b.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens");
        b.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaims");
        b.Entity<RefreshToken>(t =>
        {
            t.ToTable("RefreshTokens");
            t.Property(x => x.TokenHash).HasMaxLength(100).IsRequired();
            t.Property(x => x.ReplacedByHash).HasMaxLength(100);
            t.Property(x => x.CreatedByIp).HasMaxLength(64);
            t.HasIndex(x => x.TokenHash).IsUnique();
            t.HasIndex(x => new { x.UserId, x.FamilyId });
        });
    }
}
