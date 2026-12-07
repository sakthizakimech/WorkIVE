using System.Security.Cryptography;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HCM.Infrastructure.Identity;

/// <summary>Read access to the users of the current tenant (for notifications, approvers and seat counting).</summary>
public sealed class UserDirectory(HcmDbContext db, ITenantContext tenant) : IUserDirectory
{
    private IQueryable<AppUser> Users => db.Users.AsNoTracking().Where(u => u.TenantId == tenant.TenantId);

    private static UserDirectoryEntry Map(AppUser u) =>
        new(u.Id, u.TenantId ?? Guid.Empty, u.UserName ?? u.Email ?? "", u.Email ?? "", u.DisplayName, u.EmployeeId, u.IsTenantAdmin, u.IsActive, u.Culture, u.PhoneNumber);

    public async Task<UserDirectoryEntry?> GetAsync(Guid userId, CancellationToken ct) =>
        await Users.Where(u => u.Id == userId).FirstOrDefaultAsync(ct) is { } u ? Map(u) : null;

    public async Task<UserDirectoryEntry?> FindByEmployeeAsync(Guid employeeId, CancellationToken ct) =>
        await Users.Where(u => u.EmployeeId == employeeId && u.IsActive).FirstOrDefaultAsync(ct) is { } u ? Map(u) : null;

    public async Task<IReadOnlyList<UserDirectoryEntry>> GetManyAsync(IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        return (await Users.Where(u => ids.Contains(u.Id)).ToListAsync(ct)).Select(Map).ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, Guid>> UserIdsByEmployeeAsync(IEnumerable<Guid> employeeIds, CancellationToken ct)
    {
        var ids = employeeIds.Distinct().ToList();
        var rows = await Users.Where(u => u.EmployeeId != null && ids.Contains(u.EmployeeId.Value) && u.IsActive)
            .Select(u => new { EmployeeId = u.EmployeeId!.Value, u.Id }).ToListAsync(ct);
        return rows.GroupBy(r => r.EmployeeId).ToDictionary(g => g.Key, g => g.First().Id);
    }

    public Task<int> CountActiveUsersAsync(CancellationToken ct) => Users.CountAsync(u => u.IsActive, ct);
}

/// <summary>User administration within the current tenant (ASP.NET Core Identity).</summary>
public sealed class IdentityService(UserManager<AppUser> users, HcmDbContext db, ITenantContext tenant, ICacheService cache, IClock clock) : IIdentityService
{
    public async Task<CreatedUser> CreateUserAsync(Guid tenantId, string email, string displayName, Guid? employeeId, string culture, string? phone, bool isTenantAdmin,
        string? password, CancellationToken ct)
    {
        var normalized = users.NormalizeEmail(email.Trim());
        if (await db.Users.AnyAsync(u => u.TenantId == tenantId && u.NormalizedEmail == normalized, ct))
            throw new ConflictException($"A user with e-mail {email} already exists.");
        if (employeeId is { } emp && await db.Users.AnyAsync(u => u.TenantId == tenantId && u.EmployeeId == emp, ct))
            throw new ConflictException("This employee already has a login.");
        var user = new AppUser
        {
            Id = Guid.CreateVersion7(), TenantId = tenantId, UserName = AppUser.UserNameFor(tenantId, email), Email = email.Trim(), EmailConfirmed = true,
            DisplayName = displayName, EmployeeId = employeeId, Culture = culture, PhoneNumber = phone, IsTenantAdmin = isTenantAdmin, CreatedAt = clock.UtcNow,
            LockoutEnabled = true, MustChangePassword = password is null, PasswordChangedAt = clock.UtcNow
        };
        var temp = password ?? PasswordGenerator.Generate();
        Check(await users.CreateAsync(user, temp));
        return new CreatedUser(user.Id, password is null ? temp : null);
    }

    public async Task SetActiveAsync(Guid userId, bool active, CancellationToken ct)
    {
        var u = await RequireAsync(userId, ct);
        u.IsActive = active;
        if (!active) u.SecurityVersion++;
        Check(await users.UpdateAsync(u));
        if (!active) await RevokeAllAsync(u.Id, ct);
        await InvalidateAsync(u);
    }

    public async Task LinkEmployeeAsync(Guid userId, Guid? employeeId, CancellationToken ct)
    {
        var u = await RequireAsync(userId, ct);
        if (employeeId is { } emp && await db.Users.AnyAsync(x => x.TenantId == u.TenantId && x.EmployeeId == emp && x.Id != userId, ct))
            throw new ConflictException("This employee already has a login.");
        u.EmployeeId = employeeId;
        u.SecurityVersion++;
        Check(await users.UpdateAsync(u));
        await InvalidateAsync(u);
    }

    public async Task UpdateProfileAsync(Guid userId, string displayName, string? phone, string culture, string timeZone, CancellationToken ct)
    {
        var u = await RequireAsync(userId, ct);
        u.DisplayName = displayName; u.PhoneNumber = phone; u.Culture = culture; u.TimeZone = timeZone;
        Check(await users.UpdateAsync(u));
    }

    public async Task<string> ResetPasswordAsync(Guid userId, CancellationToken ct)
    {
        var u = await RequireAsync(userId, ct);
        var temp = PasswordGenerator.Generate();
        var token = await users.GeneratePasswordResetTokenAsync(u);
        Check(await users.ResetPasswordAsync(u, token, temp));
        u.MustChangePassword = true;
        u.SecurityVersion++;
        Check(await users.UpdateAsync(u));
        await RevokeAllAsync(u.Id, ct);
        return temp;
    }

    public async Task RevokeSessionsAsync(Guid userId, CancellationToken ct)
    {
        var u = await RequireAsync(userId, ct);
        u.SecurityVersion++;
        Check(await users.UpdateAsync(u));
        await RevokeAllAsync(u.Id, ct);
        await InvalidateAsync(u);
    }

    public async Task SetTenantAdminAsync(Guid userId, bool isAdmin, CancellationToken ct)
    {
        var u = await RequireAsync(userId, ct);
        if (!isAdmin && await db.Users.CountAsync(x => x.TenantId == u.TenantId && x.IsTenantAdmin && x.IsActive && x.Id != userId, ct) == 0)
            throw new DomainException("At least one active tenant administrator is required.", "last_admin");
        u.IsTenantAdmin = isAdmin;
        u.SecurityVersion++;
        Check(await users.UpdateAsync(u));
        await InvalidateAsync(u);
    }

    public async Task DeleteUserAsync(Guid userId, CancellationToken ct)
    {
        var u = await RequireAsync(userId, ct);
        if (u.IsTenantAdmin && await db.Users.CountAsync(x => x.TenantId == u.TenantId && x.IsTenantAdmin && x.IsActive && x.Id != userId, ct) == 0)
            throw new DomainException("The last tenant administrator cannot be deleted.", "last_admin");
        await RevokeAllAsync(u.Id, ct);
        Check(await users.DeleteAsync(u));
        await InvalidateAsync(u);
    }

    internal async Task<AppUser> RequireAsync(Guid userId, CancellationToken ct) =>
        await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.TenantId == tenant.TenantId, ct) ?? throw new NotFoundException("User", userId);

    internal Task RevokeAllAsync(Guid userId, CancellationToken ct) =>
        db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, clock.UtcNow), ct);

    private Task InvalidateAsync(AppUser u) => Task.WhenAll(cache.RemoveAsync($"t:{u.TenantId}:access:{u.Id}"), cache.RemoveAsync($"user:sv:{u.Id}"));

    internal static void Check(IdentityResult r)
    {
        if (!r.Succeeded) throw new DomainException(string.Join(" ", r.Errors.Select(e => e.Description)), "identity_error");
    }
}

public sealed class UserAdminService(UserManager<AppUser> users, HcmDbContext db, ITenantContext tenant, IdentityService identity, IClock clock) : IUserAdminService
{
    public async Task<PagedResult<UserListItem>> SearchAsync(string? search, bool? active, int page, int pageSize, CancellationToken ct)
    {
        var q = db.Users.AsNoTracking().Where(u => u.TenantId == tenant.TenantId);
        if (!string.IsNullOrWhiteSpace(search)) { var s = search.Trim(); q = q.Where(u => u.DisplayName.Contains(s) || u.Email!.Contains(s)); }
        if (active is { } a) q = q.Where(u => u.IsActive == a);
        var size = Math.Clamp(pageSize, 1, 100);
        var p = Math.Max(page, 1);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(u => u.DisplayName).Skip((p - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<UserListItem>(rows.Select(Map).ToList(), total, p, size);
    }

    public async Task<UserListItem?> GetAsync(Guid userId, CancellationToken ct) =>
        await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.TenantId == tenant.TenantId, ct) is { } u ? Map(u) : null;

    public async Task UnlockAsync(Guid userId, CancellationToken ct)
    {
        var u = await identity.RequireAsync(userId, ct);
        IdentityService.Check(await users.SetLockoutEndDateAsync(u, null));
        IdentityService.Check(await users.ResetAccessFailedCountAsync(u));
    }

    public async Task ResetMfaAsync(Guid userId, CancellationToken ct)
    {
        var u = await identity.RequireAsync(userId, ct);
        IdentityService.Check(await users.SetTwoFactorEnabledAsync(u, false));
        IdentityService.Check(await users.ResetAuthenticatorKeyAsync(u));
        await identity.RevokeAllAsync(u.Id, ct);
    }

    public async Task DeactivateAndScrubAsync(Guid userId, CancellationToken ct)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == userId, ct);
        if (u is null) return;
        var token = "anon-" + u.Id.ToString("N")[..8];
        u.IsActive = false;
        u.SecurityVersion++;
        u.DisplayName = "Former employee";
        u.Email = $"{token}@anonymised.invalid";
        u.UserName = AppUser.UserNameFor(u.TenantId, u.Email);
        u.PhoneNumber = null;
        u.EmployeeId = null;
        u.TwoFactorEnabled = false;
        IdentityService.Check(await users.UpdateAsync(u));
        await users.UpdateNormalizedEmailAsync(u);
        await users.UpdateNormalizedUserNameAsync(u);
        IdentityService.Check(await users.UpdateAsync(u));
        IdentityService.Check(await users.RemovePasswordAsync(u));
        await identity.RevokeAllAsync(u.Id, ct);
    }

    private UserListItem Map(AppUser u) => new(u.Id, u.Email ?? "", u.DisplayName, u.EmployeeId, u.IsActive, u.IsTenantAdmin, u.TwoFactorEnabled,
        u.LockoutEnd is { } end && end > clock.UtcNow, u.LastLoginAt, u.Culture);
}

internal static class PasswordGenerator
{
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", Lower = "abcdefghijkmnopqrstuvwxyz", Digits = "23456789", Symbols = "!@#$%*?-";

    public static string Generate(int length = 14)
    {
        var all = Upper + Lower + Digits + Symbols;
        var chars = new List<char>
        {
            Upper[RandomNumberGenerator.GetInt32(Upper.Length)], Lower[RandomNumberGenerator.GetInt32(Lower.Length)],
            Digits[RandomNumberGenerator.GetInt32(Digits.Length)], Symbols[RandomNumberGenerator.GetInt32(Symbols.Length)]
        };
        while (chars.Count < length) chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
        return new string(chars.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)).ToArray());
    }
}
