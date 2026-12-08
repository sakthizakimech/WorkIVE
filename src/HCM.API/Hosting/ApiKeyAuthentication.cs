using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using HCM.Application.Common.Abstractions;
using HCM.Domain.Security;
using HCM.Infrastructure.Identity;
using HCM.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HCM.API.Endpoints;

/// <summary>
/// "X-Api-Key: hcm_xxxxxxxx.secret" authentication for integrations and attendance devices. The key acts for its tenant with the
/// scopes (permission codes) it was issued with; <see cref="EndpointConventions"/> rejects operations outside them.
/// </summary>
public sealed class ApiKeyAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    HcmDbContext db, ICacheService cache, IClock clock) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public new const string Scheme = "ApiKey";
    public const string Header = "X-Api-Key";
    public const string ScopeClaim = "scope";

    private sealed record CachedKey(Guid Id, Guid TenantId, string Name, string Hash, List<string> Scopes, DateTime? ExpiresAt, bool Revoked);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(Header, out var values) || values.ToString() is not { Length: > 10 } raw) return AuthenticateResult.NoResult();
        var dot = raw.IndexOf('.');
        if (dot <= 0) return AuthenticateResult.Fail("Malformed API key.");
        var prefix = raw[..dot];
        var key = await cache.GetOrCreateAsync($"apikey:{prefix}", async ct =>
            await db.Set<ApiKey>().IgnoreQueryFilters().AsNoTracking().Where(k => k.Prefix == prefix && !k.IsDeleted)
                .Select(k => new CachedKey(k.Id, k.TenantId, k.Name, k.KeyHash, k.Scopes, k.ExpiresAt, k.IsRevoked)).FirstOrDefaultAsync(ct),
            TimeSpan.FromMinutes(5), Context.RequestAborted);
        if (key is null) return AuthenticateResult.Fail("Unknown API key.");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(key.Hash))) return AuthenticateResult.Fail("Invalid API key.");
        if (key.Revoked || key.ExpiresAt is { } exp && exp <= clock.UtcNow) return AuthenticateResult.Fail("API key revoked or expired.");

        var claims = new List<Claim>
        {
            new(HcmClaims.UserId, key.Id.ToString()), new(HcmClaims.TenantId, key.TenantId.ToString()), new(HcmClaims.Name, $"API: {key.Name}"),
            new(HcmClaims.ApiKey, prefix), new(HcmClaims.TenantAdmin, "1"), new(HcmClaims.Culture, "en")
        };
        claims.AddRange(key.Scopes.Select(s => new Claim(ScopeClaim, s)));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme, HcmClaims.Name, null)), Scheme));
    }
}
