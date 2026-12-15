using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Domain.Common;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using HCM.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace HCM.Infrastructure.Identity;

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "workive-hcm";
    public string Audience { get; set; } = "workive-hcm";
    /// <summary>HMAC-SHA256 key, at least 32 bytes.</summary>
    public string SigningKey { get; set; } = default!;
    public SymmetricSecurityKey Key => new(Encoding.UTF8.GetBytes(SigningKey));
}

/// <summary>Password, SSO and MFA sign-in with short-lived JWT access tokens and rotating, reuse-detecting refresh tokens.</summary>
public sealed class AuthService(
    UserManager<AppUser> users, HcmDbContext db, ITenantContext tenantContext, ISettingsProvider<SecuritySettings> securitySettings, IFeatureGate features,
    IOptions<JwtOptions> jwtOptions, IConfiguration configuration, IEmailSender email, ICacheService cache, IClock clock, ILogger<AuthService> logger) : IAuthService
{
    private const string PasswordHistoryProvider = "[PasswordHistory]";
    private const string MfaPurpose = "mfa";
    private static readonly Dictionary<string, (string Metadata, string ClientIdKey)> ExternalProviders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["google"] = ("https://accounts.google.com/.well-known/openid-configuration", "Auth:Google:ClientId"),
        ["microsoft"] = ("https://login.microsoftonline.com/common/v2.0/.well-known/openid-configuration", "Auth:Microsoft:ClientId"),
    };
    private static readonly Dictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> OidcConfigs = new();
    private readonly JwtOptions _jwt = jwtOptions.Value;

    // ---------------- Login ----------------

    public async Task<LoginResult> LoginAsync(string? tenantSubdomain, string email, string password, string? ip, string? userAgent, CancellationToken ct)
    {
        var (candidates, tenant) = await FindCandidatesAsync(tenantSubdomain, email, ct);
        if (candidates.Count > 1)
        {
            // Same e-mail in several organisations: verify the password against them and let the user choose.
            var valid = new List<AppUser>();
            foreach (var c in candidates) if (c.IsActive && await users.CheckPasswordAsync(c, password)) valid.Add(c);
            if (valid.Count == 0) return await FailAsync(null, null, email, ip, userAgent, "invalid_credentials", "password", ct);
            if (valid.Count > 1)
            {
                var ids = valid.Select(v => v.TenantId).ToList();
                var choices = await db.Set<Tenant>().AsNoTracking().Where(t => ids.Contains(t.Id)).Select(t => new TenantChoice(t.Id, t.Name, t.Subdomain)).ToListAsync(ct);
                return new LoginResult(false, null, false, null, false, "select_tenant", choices);
            }
            candidates = valid;
        }
        var user = candidates.FirstOrDefault();
        if (user is null) return await FailAsync(tenant?.Id, null, email, ip, userAgent, "invalid_credentials", "password", ct);

        using var scope = tenantContext.BeginScope(user.TenantId);
        var policy = await PolicyAsync(user, ct);
        var blocked = await CheckAccountAsync(user, ip, policy, ct);
        if (blocked is not null) return await FailAsync(user.TenantId, user.Id, email, ip, userAgent, blocked, "password", ct);

        if (!await users.CheckPasswordAsync(user, password))
        {
            await RegisterFailureAsync(user, policy);
            return await FailAsync(user.TenantId, user.Id, email, ip, userAgent, "invalid_credentials", "password", ct);
        }
        await users.ResetAccessFailedCountAsync(user);

        if (user.TwoFactorEnabled)
            return new LoginResult(false, null, true, IssueMfaChallenge(user), false, null);
        return await CompleteLoginAsync(user, policy, ip, userAgent, "password", ct);
    }

    public async Task<LoginResult> VerifyMfaAsync(string challengeToken, string code, bool isRecoveryCode, string? ip, string? userAgent, CancellationToken ct)
    {
        var principal = Validate(challengeToken, expectPurpose: MfaPurpose);
        if (principal is null || !Guid.TryParse(principal.FindFirstValue(HcmClaims.UserId), out var userId))
            return new LoginResult(false, null, false, null, false, "mfa_challenge_expired");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return new LoginResult(false, null, false, null, false, "mfa_challenge_expired");
        using var scope = tenantContext.BeginScope(user.TenantId);
        var policy = await PolicyAsync(user, ct);
        var blocked = await CheckAccountAsync(user, ip, policy, ct);
        if (blocked is not null) return await FailAsync(user.TenantId, user.Id, user.Email!, ip, userAgent, blocked, "mfa", ct);
        var ok = isRecoveryCode
            ? (await users.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded
            : await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code);
        if (!ok)
        {
            await RegisterFailureAsync(user, policy);
            var failed = await FailAsync(user.TenantId, user.Id, user.Email!, ip, userAgent, "invalid_mfa_code", "mfa", ct);
            return failed with { RequiresMfa = true, MfaChallengeToken = challengeToken };
        }
        await users.ResetAccessFailedCountAsync(user);
        return await CompleteLoginAsync(user, policy, ip, userAgent, isRecoveryCode ? "mfa-recovery" : "mfa", ct);
    }

    public async Task<LoginResult> ExternalLoginAsync(string provider, string idToken, string? tenantSubdomain, string? ip, string? userAgent, CancellationToken ct)
    {
        if (!ExternalProviders.TryGetValue(provider, out var cfg) || configuration[cfg.ClientIdKey] is not { Length: > 0 } clientId)
            return new LoginResult(false, null, false, null, false, "provider_not_configured");
        string? email;
        try
        {
            ConfigurationManager<OpenIdConnectConfiguration> manager;
            lock (OidcConfigs)
            {
                if (!OidcConfigs.TryGetValue(provider, out manager!))
                    OidcConfigs[provider] = manager = new ConfigurationManager<OpenIdConnectConfiguration>(cfg.Metadata, new OpenIdConnectConfigurationRetriever());
            }
            var oidc = await manager.GetConfigurationAsync(ct);
            var result = await new JwtSecurityTokenHandler().ValidateTokenAsync(idToken, new TokenValidationParameters
            {
                ValidAudience = clientId,
                IssuerSigningKeys = oidc.SigningKeys,
                ValidateIssuer = true,
                // Microsoft's multi-tenant metadata uses a {tenantid} template; accept any concrete Entra issuer.
                IssuerValidator = (iss, _, _) => iss.StartsWith("https://accounts.google.com", StringComparison.Ordinal) || iss == "accounts.google.com"
                    || iss.StartsWith("https://login.microsoftonline.com/", StringComparison.Ordinal) ? iss : throw new SecurityTokenInvalidIssuerException("Untrusted issuer."),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromMinutes(2)
            });
            if (!result.IsValid) return new LoginResult(false, null, false, null, false, "invalid_external_token");
            email = result.ClaimsIdentity.FindFirst("email")?.Value ?? result.ClaimsIdentity.FindFirst("preferred_username")?.Value;
            if (provider.Equals("google", StringComparison.OrdinalIgnoreCase) && result.ClaimsIdentity.FindFirst("email_verified")?.Value != "true")
                return new LoginResult(false, null, false, null, false, "email_not_verified");
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException or InvalidOperationException or HttpRequestException)
        {
            logger.LogInformation(ex, "External token rejected for {Provider}", provider);
            return new LoginResult(false, null, false, null, false, "invalid_external_token");
        }
        if (string.IsNullOrEmpty(email)) return new LoginResult(false, null, false, null, false, "invalid_external_token");

        var (candidates, tenant) = await FindCandidatesAsync(tenantSubdomain, email, ct);
        if (candidates.Count > 1)
        {
            var ids = candidates.Select(c => c.TenantId).ToList();
            var choices = await db.Set<Tenant>().AsNoTracking().Where(t => ids.Contains(t.Id)).Select(t => new TenantChoice(t.Id, t.Name, t.Subdomain)).ToListAsync(ct);
            return new LoginResult(false, null, false, null, false, "select_tenant", choices);
        }
        var user = candidates.FirstOrDefault();
        if (user is null) return await FailAsync(tenant?.Id, null, email, ip, userAgent, "no_account", provider, ct);
        using var scope = tenantContext.BeginScope(user.TenantId);
        if (user.TenantId is not null && !await features.IsModuleEnabledAsync(Modules.Sso, ct))
            return await FailAsync(user.TenantId, user.Id, email, ip, userAgent, "sso_not_enabled", provider, ct);
        var policy = await PolicyAsync(user, ct);
        var blocked = await CheckAccountAsync(user, ip, policy, ct);
        if (blocked is not null) return await FailAsync(user.TenantId, user.Id, email, ip, userAgent, blocked, provider, ct);
        return await CompleteLoginAsync(user, policy, ip, userAgent, provider.ToLowerInvariant(), ct);
    }

    // ---------------- Tokens ----------------

    public async Task<LoginResult> RefreshAsync(string refreshToken, string? ip, CancellationToken ct)
    {
        var hash = Hash(refreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        var now = clock.UtcNow;
        if (token is null) return new LoginResult(false, null, false, null, false, "invalid_refresh_token");
        if (token.RevokedAt is not null)
        {
            if (token.ReplacedByHash is not null)
            {
                // A rotated token was presented again: assume theft and kill the whole session family.
                logger.LogWarning("Refresh token reuse detected for user {UserId}", token.UserId);
                await RevokeFamilyAsync(token.FamilyId, ct);
            }
            return new LoginResult(false, null, false, null, false, "invalid_refresh_token");
        }
        if (token.ExpiresAt <= now) return new LoginResult(false, null, false, null, false, "refresh_token_expired");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == token.UserId, ct);
        if (user is null || !user.IsActive) return new LoginResult(false, null, false, null, false, "account_disabled");
        using var scope = tenantContext.BeginScope(token.TenantId);
        if (token.TenantId is { } tid && await TenantBlockedAsync(tid, user, ct) is { } reason) return new LoginResult(false, null, false, null, false, reason);
        var policy = await PolicyAsync(user, ct);
        var (raw, entity) = NewRefreshToken(user, token.TenantId, token.FamilyId, policy, ip);
        token.RevokedAt = now;
        token.ReplacedByHash = entity.TokenHash;
        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(ct);
        return new LoginResult(true, Issue(user, token.TenantId, policy, raw, entity.ExpiresAt), false, null, user.MustChangePassword, null);
    }

    public async Task LogoutAsync(string refreshToken, CancellationToken ct)
    {
        var hash = Hash(refreshToken);
        var token = await db.RefreshTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is not null) await RevokeFamilyAsync(token.FamilyId, ct);
    }

    public async Task<AuthTokens> SwitchTenantAsync(Guid userId, Guid tenantId, CancellationToken ct)
    {
        var current = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("User", userId);
        var target = await db.Users.FirstOrDefaultAsync(u => u.TenantId == tenantId && u.NormalizedEmail == current.NormalizedEmail && u.IsActive, ct)
            ?? throw new ForbiddenException("You do not have an account in that organisation.");
        using var scope = tenantContext.BeginScope(tenantId);
        if (await TenantBlockedAsync(tenantId, target, ct) is { } reason) throw new ForbiddenException($"Access denied: {reason}.");
        var policy = await PolicyAsync(target, ct);
        var (raw, entity) = NewRefreshToken(target, tenantId, Guid.CreateVersion7(), policy, null);
        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(ct);
        return Issue(target, tenantId, policy, raw, entity.ExpiresAt);
    }

    // ---------------- Passwords ----------------

    public async Task ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("User", userId);
        using var scope = tenantContext.BeginScope(user.TenantId);
        var policy = await PolicyAsync(user, ct);
        await EnsureNotReusedAsync(user, newPassword, policy, ct);
        var previousHash = user.PasswordHash;
        var r = await users.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!r.Succeeded) throw new DomainException(r.Errors.Any(e => e.Code == "PasswordMismatch") ? "Current password is incorrect." : string.Join(" ", r.Errors.Select(e => e.Description)), "password_change_failed");
        await RememberPasswordAsync(user, previousHash, policy, ct);
        user.MustChangePassword = false;
        user.PasswordChangedAt = clock.UtcNow;
        await users.UpdateAsync(user);
    }

    public async Task RequestPasswordResetAsync(string? tenantSubdomain, string emailAddress, CancellationToken ct)
    {
        var (candidates, _) = await FindCandidatesAsync(tenantSubdomain, emailAddress, ct);
        foreach (var user in candidates.Where(u => u.IsActive))
        {
            var token = await users.GeneratePasswordResetTokenAsync(user);
            var sub = user.TenantId is { } tid ? await db.Set<Tenant>().AsNoTracking().Where(t => t.Id == tid).Select(t => t.Subdomain).FirstOrDefaultAsync(ct) : null;
            var baseUrl = (configuration["App:PublicUrl"] ?? "https://localhost:5173").TrimEnd('/');
            var link = $"{baseUrl}/reset-password?email={Uri.EscapeDataString(user.Email!)}&token={Uri.EscapeDataString(token)}{(sub is null ? "" : "&tenant=" + sub)}";
            var arabic = user.Culture.StartsWith("ar", StringComparison.OrdinalIgnoreCase);
            var body = arabic
                ? $"<p dir=\"rtl\">مرحبًا {WebUtility.HtmlEncode(user.DisplayName)}،</p><p dir=\"rtl\">لإعادة تعيين كلمة المرور، <a href=\"{link}\">اضغط هنا</a>. الرابط صالح لمدة ساعة واحدة.</p>"
                : $"<p>Hello {WebUtility.HtmlEncode(user.DisplayName)},</p><p>To reset your password <a href=\"{link}\">click here</a>. The link is valid for one hour. If you did not request this, you can ignore this e-mail.</p>";
            await email.SendAsync(new EmailMessage([user.Email!], arabic ? "إعادة تعيين كلمة المرور" : "Reset your password", body), ct);
        }
    }

    public async Task ResetPasswordAsync(string? tenantSubdomain, string emailAddress, string token, string newPassword, CancellationToken ct)
    {
        var (candidates, _) = await FindCandidatesAsync(tenantSubdomain, emailAddress, ct);
        var user = candidates.FirstOrDefault(u => u.IsActive) ?? throw new DomainException("The reset link is invalid or has expired.", "invalid_reset_token");
        using var scope = tenantContext.BeginScope(user.TenantId);
        var policy = await PolicyAsync(user, ct);
        Application.Features.Security.PasswordPolicy.Ensure(newPassword, policy);
        await EnsureNotReusedAsync(user, newPassword, policy, ct);
        var previousHash = user.PasswordHash;
        var r = await users.ResetPasswordAsync(user, token, newPassword);
        if (!r.Succeeded) throw new DomainException("The reset link is invalid or has expired.", "invalid_reset_token");
        await RememberPasswordAsync(user, previousHash, policy, ct);
        user.MustChangePassword = false;
        user.PasswordChangedAt = clock.UtcNow;
        user.SecurityVersion++;
        await users.UpdateAsync(user);
        await users.SetLockoutEndDateAsync(user, null);
        await RevokeUserAsync(user.Id, ct);
        await cache.RemoveAsync($"user:sv:{user.Id}", ct);
    }

    // ---------------- MFA ----------------

    public async Task<MfaSetup> BeginMfaSetupAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("User", userId);
        if (user.TwoFactorEnabled) throw new ConflictException("Multi-factor authentication is already enabled.");
        await users.ResetAuthenticatorKeyAsync(user);
        var key = await users.GetAuthenticatorKeyAsync(user) ?? throw new InvalidOperationException("Authenticator key was not generated.");
        var issuer = Uri.EscapeDataString(configuration["App:Name"] ?? "WorkIVE HCM");
        return new MfaSetup(key, $"otpauth://totp/{issuer}:{Uri.EscapeDataString(user.Email!)}?secret={key}&issuer={issuer}&digits=6");
    }

    public async Task<IReadOnlyList<string>> EnableMfaAsync(Guid userId, string code, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("User", userId);
        if (!await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code))
            throw new DomainException("The verification code is not valid.", "invalid_mfa_code");
        await users.SetTwoFactorEnabledAsync(user, true);
        return (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10) ?? []).ToList();
    }

    public async Task DisableMfaAsync(Guid userId, string password, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("User", userId);
        if (!await users.CheckPasswordAsync(user, password)) throw new DomainException("Password is incorrect.", "invalid_password");
        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user);
    }

    // ---------------- Helpers ----------------

    private async Task<(List<AppUser> Users, Tenant? Tenant)> FindCandidatesAsync(string? subdomain, string emailAddress, CancellationToken ct)
    {
        var normalized = users.NormalizeEmail(emailAddress.Trim());
        Tenant? tenant = null;
        if (!string.IsNullOrWhiteSpace(subdomain))
        {
            var sub = subdomain.Trim().ToLowerInvariant();
            tenant = await db.Set<Tenant>().AsNoTracking().FirstOrDefaultAsync(t => t.Subdomain == sub, ct);
            if (tenant is null) return ([], null);
            return (await db.Users.Where(u => u.TenantId == tenant.Id && u.NormalizedEmail == normalized).ToListAsync(ct), tenant);
        }
        return (await db.Users.Where(u => u.NormalizedEmail == normalized).ToListAsync(ct), null);
    }

    private async Task<SecuritySettings> PolicyAsync(AppUser user, CancellationToken ct) =>
        user.TenantId is null ? new SecuritySettings() : await securitySettings.GetAsync(null, ct);

    /// <summary>Returns a failure code when the account may not sign in right now.</summary>
    private async Task<string?> CheckAccountAsync(AppUser user, string? ip, SecuritySettings policy, CancellationToken ct)
    {
        if (!user.IsActive) return "account_disabled";
        if (user.LockoutEnd is { } end && end > clock.UtcNow) return "account_locked";
        if (user.TenantId is { } tid && await TenantBlockedAsync(tid, user, ct) is { } reason) return reason;
        if (policy.AllowedIpRanges.Count > 0 && !IpRanges.IsAllowed(ip, policy.AllowedIpRanges)) return "ip_not_allowed";
        return null;
    }

    private async Task<string?> TenantBlockedAsync(Guid tenantId, AppUser user, CancellationToken ct)
    {
        var t = await db.Set<Tenant>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == tenantId, ct);
        if (t is null || t.Status == TenantStatus.Cancelled) return "tenant_cancelled";
        // Suspended organisations stay reachable for their administrators so they can settle billing.
        if (t.Status == TenantStatus.Suspended && !user.IsTenantAdmin) return "tenant_suspended";
        return null;
    }

    private async Task RegisterFailureAsync(AppUser user, SecuritySettings policy)
    {
        user.AccessFailedCount++;
        if (policy.MaxFailedAttempts > 0 && user.AccessFailedCount >= policy.MaxFailedAttempts)
        {
            user.LockoutEnd = clock.UtcNow.AddMinutes(Math.Max(1, policy.LockoutMinutes));
            user.AccessFailedCount = 0;
        }
        await users.UpdateAsync(user);
    }

    private async Task<LoginResult> FailAsync(Guid? tenantId, Guid? userId, string userName, string? ip, string? ua, string reason, string method, CancellationToken ct)
    {
        db.Set<LoginHistory>().Add(LoginHistory.Record(tenantId, userId, userName, clock.UtcNow, ip, ua, false, reason, method));
        await db.SaveChangesAsync(ct);
        return new LoginResult(false, null, false, null, false, reason);
    }

    private async Task<LoginResult> CompleteLoginAsync(AppUser user, SecuritySettings policy, string? ip, string? ua, string method, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var mustChange = user.MustChangePassword || (policy.PasswordExpiryDays > 0 && user.PasswordChangedAt is { } changed && changed.AddDays(policy.PasswordExpiryDays) < now);
        user.LastLoginAt = now;
        user.MustChangePassword = mustChange;
        await users.UpdateAsync(user);
        await EnforceSessionLimitAsync(user, policy, ct);
        var (raw, entity) = NewRefreshToken(user, user.TenantId, Guid.CreateVersion7(), policy, ip);
        db.RefreshTokens.Add(entity);
        db.Set<LoginHistory>().Add(LoginHistory.Record(user.TenantId, user.Id, user.Email ?? user.UserName!, now, ip, ua, true, null, method));
        await db.SaveChangesAsync(ct);
        return new LoginResult(true, Issue(user, user.TenantId, policy, raw, entity.ExpiresAt), false, null, mustChange, null);
    }

    private async Task EnforceSessionLimitAsync(AppUser user, SecuritySettings policy, CancellationToken ct)
    {
        if (policy.MaxConcurrentSessions <= 0) return;
        var now = clock.UtcNow;
        var families = await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null && t.ExpiresAt > now)
            .GroupBy(t => t.FamilyId).Select(g => new { g.Key, Last = g.Max(t => t.CreatedAt) }).OrderByDescending(x => x.Last).ToListAsync(ct);
        foreach (var f in families.Skip(policy.MaxConcurrentSessions - 1)) await RevokeFamilyAsync(f.Key, ct);
    }

    private (string Raw, RefreshToken Entity) NewRefreshToken(AppUser user, Guid? tenantId, Guid family, SecuritySettings policy, string? ip)
    {
        var raw = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(48));
        var now = clock.UtcNow;
        return (raw, new RefreshToken
        {
            UserId = user.Id, TenantId = tenantId, TokenHash = Hash(raw), CreatedAt = now, ExpiresAt = now.AddDays(Math.Clamp(policy.RefreshTokenDays, 1, 90)),
            CreatedByIp = ip, FamilyId = family
        });
    }

    private AuthTokens Issue(AppUser user, Guid? tenantId, SecuritySettings policy, string refreshToken, DateTime refreshExpires)
    {
        var expires = clock.UtcNow.AddMinutes(Math.Clamp(policy.AccessTokenMinutes, 5, 240));
        var claims = new List<Claim>
        {
            new(HcmClaims.UserId, user.Id.ToString()),
            new(HcmClaims.Name, user.DisplayName),
            new(HcmClaims.Email, user.Email ?? ""),
            new(HcmClaims.Culture, user.Culture),
            new(HcmClaims.TimeZone, user.TimeZone),
            new(HcmClaims.SecurityVersion, user.SecurityVersion.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
        };
        if (tenantId is { } tid) claims.Add(new Claim(HcmClaims.TenantId, tid.ToString()));
        if (user.EmployeeId is { } emp) claims.Add(new Claim(HcmClaims.EmployeeId, emp.ToString()));
        if (user.IsTenantAdmin) claims.Add(new Claim(HcmClaims.TenantAdmin, "1"));
        if (user.IsPlatformAdmin) claims.Add(new Claim(HcmClaims.PlatformAdmin, "1"));
        var token = new JwtSecurityToken(_jwt.Issuer, _jwt.Audience, claims, clock.UtcNow, expires, new SigningCredentials(_jwt.Key, SecurityAlgorithms.HmacSha256));
        return new AuthTokens(new JwtSecurityTokenHandler().WriteToken(token), expires, refreshToken, refreshExpires);
    }

    private string IssueMfaChallenge(AppUser user)
    {
        var token = new JwtSecurityToken(_jwt.Issuer, _jwt.Audience,
            [new Claim(HcmClaims.UserId, user.Id.ToString()), new Claim(HcmClaims.Purpose, MfaPurpose)], clock.UtcNow, clock.UtcNow.AddMinutes(5),
            new SigningCredentials(_jwt.Key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private ClaimsPrincipal? Validate(string token, string expectPurpose)
    {
        try
        {
            var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
            var principal = handler.ValidateToken(token, new TokenValidationParameters
            {
                ValidIssuer = _jwt.Issuer, ValidAudience = _jwt.Audience, IssuerSigningKey = _jwt.Key, ClockSkew = TimeSpan.FromSeconds(30)
            }, out _);
            return principal.FindFirstValue(HcmClaims.Purpose) == expectPurpose ? principal : null;
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        {
            return null;
        }
    }

    private Task RevokeFamilyAsync(Guid family, CancellationToken ct) =>
        db.RefreshTokens.Where(t => t.FamilyId == family && t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, clock.UtcNow), ct);

    private Task RevokeUserAsync(Guid userId, CancellationToken ct) =>
        db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, clock.UtcNow), ct);

    private async Task EnsureNotReusedAsync(AppUser user, string newPassword, SecuritySettings policy, CancellationToken ct)
    {
        if (policy.PasswordHistory <= 0) return;
        var hashes = await db.UserTokens.AsNoTracking().Where(t => t.UserId == user.Id && t.LoginProvider == PasswordHistoryProvider).Select(t => t.Value).ToListAsync(ct);
        if (user.PasswordHash is not null) hashes.Add(user.PasswordHash);
        foreach (var h in hashes.Where(h => h is not null))
            if (users.PasswordHasher.VerifyHashedPassword(user, h!, newPassword) != PasswordVerificationResult.Failed)
                throw new DomainException($"You cannot reuse any of your last {policy.PasswordHistory} passwords.", "password_reused");
    }

    private async Task RememberPasswordAsync(AppUser user, string? previousHash, SecuritySettings policy, CancellationToken ct)
    {
        if (previousHash is null || policy.PasswordHistory <= 0) return;
        db.UserTokens.Add(new IdentityUserToken<Guid> { UserId = user.Id, LoginProvider = PasswordHistoryProvider, Name = clock.UtcNow.Ticks.ToString(), Value = previousHash });
        var old = await db.UserTokens.Where(t => t.UserId == user.Id && t.LoginProvider == PasswordHistoryProvider).OrderByDescending(t => t.Name)
            .Skip(Math.Max(0, policy.PasswordHistory - 2)).ToListAsync(ct);
        db.UserTokens.RemoveRange(old);
        await db.SaveChangesAsync(ct);
    }

    internal static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

/// <summary>CIDR allow-list check (IPv4 and IPv6).</summary>
public static class IpRanges
{
    public static bool IsAllowed(string? ip, IEnumerable<string> ranges)
    {
        if (ip is null || !IPAddress.TryParse(ip, out var address)) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        foreach (var range in ranges)
        {
            var parts = range.Split('/');
            if (!IPAddress.TryParse(parts[0], out var network)) continue;
            if (parts.Length == 1) { if (network.Equals(address)) return true; continue; }
            if (!int.TryParse(parts[1], out var bits) || network.AddressFamily != address.AddressFamily) continue;
            var a = address.GetAddressBytes();
            var n = network.GetAddressBytes();
            var match = true;
            for (var i = 0; i < a.Length && bits > 0; i++, bits -= 8)
            {
                var mask = bits >= 8 ? (byte)0xFF : (byte)(0xFF << (8 - bits));
                if ((a[i] & mask) != (n[i] & mask)) { match = false; break; }
            }
            if (match) return true;
        }
        return false;
    }
}
