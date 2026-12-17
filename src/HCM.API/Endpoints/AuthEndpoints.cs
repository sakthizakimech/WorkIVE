using System.Text.Json;
using HCM.Application.Common.Abstractions;
using HCM.Application.Features.Security;
using HCM.Application.Features.Tenancy;
using HCM.Infrastructure.Integrations;
using MediatR;
using Microsoft.Extensions.Options;

namespace HCM.API.Endpoints;

public static class RateLimits
{
    public const string Sensitive = "sensitive";
    public const string Api = "api";
    public const string ClientErrors = "client-errors";
}

/// <summary>
/// Sign-in flows. Tokens are returned in the body (mobile/API clients) and the refresh token is also set as an HttpOnly, Secure,
/// SameSite=Strict cookie scoped to the auth path, so browser clients never need to store it in script-accessible storage.
/// </summary>
public static class AuthEndpoints
{
    public const string RefreshCookie = "hcm_rt";
    private const string CookiePath = "/api/v1/auth";

    public static void MapAuth(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/auth").WithTags("Authentication");
        g.MapPost("/login", (HttpContext http, ISender sender, IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json, CancellationToken ct) =>
            SendLogin<LoginCommand>(http, sender, json.Value.SerializerOptions, ct)).AllowAnonymous().RequireRateLimiting(RateLimits.Sensitive);
        g.MapPost("/mfa", (HttpContext http, ISender sender, IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json, CancellationToken ct) =>
            SendLogin<VerifyMfaCommand>(http, sender, json.Value.SerializerOptions, ct)).AllowAnonymous().RequireRateLimiting(RateLimits.Sensitive);
        g.MapPost("/external", (HttpContext http, ISender sender, IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json, CancellationToken ct) =>
            SendLogin<ExternalLoginCommand>(http, sender, json.Value.SerializerOptions, ct)).AllowAnonymous().RequireRateLimiting(RateLimits.Sensitive);
        g.MapPost("/refresh", async (HttpContext http, ISender sender, IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json, CancellationToken ct) =>
        {
            var body = await ReadOptionalAsync(http);
            var token = body?.GetValueOrDefault("refreshToken") ?? http.Request.Cookies[RefreshCookie];
            if (string.IsNullOrEmpty(token)) return Results.Problem(statusCode: 401, title: "No refresh token.", extensions: new Dictionary<string, object?> { ["code"] = "invalid_refresh_token" });
            var result = await sender.Send(new RefreshTokenCommand(token, http.Connection.RemoteIpAddress?.ToString()), ct);
            return LoginResponse(http, result, json.Value.SerializerOptions);
        }).AllowAnonymous().RequireRateLimiting(RateLimits.Sensitive);
        g.MapPost("/logout", async (HttpContext http, ISender sender, CancellationToken ct) =>
        {
            var body = await ReadOptionalAsync(http);
            var token = body?.GetValueOrDefault("refreshToken") ?? http.Request.Cookies[RefreshCookie];
            if (!string.IsNullOrEmpty(token)) await sender.Send(new LogoutCommand(token), ct);
            http.Response.Cookies.Delete(RefreshCookie, new CookieOptions { Path = CookiePath, Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict });
            return Results.NoContent();
        }).AllowAnonymous();
        g.MapPost("/switch-tenant/{tenantId:guid}", async (Guid tenantId, HttpContext http, ISender sender, CancellationToken ct) =>
        {
            var tokens = await sender.Send(new SwitchTenantCommand(tenantId), ct);
            SetCookie(http, tokens);
            return Results.Ok(tokens);
        });
        g.Post<ForgotPasswordCommand>("/forgot-password").RequireRateLimiting(RateLimits.Sensitive);
        g.Post<ResetPasswordCommand>("/reset-password").RequireRateLimiting(RateLimits.Sensitive);
        g.Post<ChangePasswordCommand>("/change-password").RequireRateLimiting(RateLimits.Sensitive);
        g.Post<BeginMfaSetupCommand>("/mfa/setup");
        g.Post<EnableMfaCommand>("/mfa/enable");
        g.Post<DisableMfaCommand>("/mfa/disable");

        // Payment provider webhook: signature verified by the gateway adapter, then processed idempotently.
        api.MapPost("/billing/webhooks/payments", async (HttpContext http, IPaymentWebhookParser parser, ISender sender, CancellationToken ct) =>
        {
            using var reader = new StreamReader(http.Request.Body);
            var payload = await reader.ReadToEndAsync(ct);
            PaymentWebhookEvent? evt;
            try { evt = await parser.ParseAsync(payload, http.Request.Headers["Stripe-Signature"].ToString(), ct); }
            catch (UnauthorizedAccessException) { return Results.Unauthorized(); }
            if (evt is null) return Results.Ok(new { handled = false });
            var handled = await sender.Send(new HandlePaymentWebhookCommand(evt), ct);
            return Results.Ok(new { handled });
        }).AllowAnonymous().WithTags("Billing").ExcludeFromDescription();
    }

    private static async Task<IResult> SendLogin<T>(HttpContext http, ISender sender, JsonSerializerOptions json, CancellationToken ct) where T : IRequest<LoginResult>
    {
        var request = await RequestBinder.BindAsync<T>(http, json);
        var result = await sender.Send(request, ct);
        return LoginResponse(http, result, json);
    }

    private static IResult LoginResponse(HttpContext http, LoginResult result, JsonSerializerOptions json)
    {
        if (result.Tokens is not null) SetCookie(http, result.Tokens);
        if (result.Succeeded || result.RequiresMfa || result.Error == "select_tenant") return Results.Json(result, json);
        // Failed sign-ins share one status so callers cannot distinguish unknown accounts from bad passwords.
        return Results.Json(result, json, statusCode: result.Error is "account_locked" or "ip_not_allowed" or "tenant_suspended" or "tenant_cancelled" ? 403 : 401);
    }

    private static void SetCookie(HttpContext http, AuthTokens tokens) =>
        http.Response.Cookies.Append(RefreshCookie, tokens.RefreshToken, new CookieOptions
        {
            HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = CookiePath, Expires = tokens.RefreshTokenExpiresAt, IsEssential = true
        });

    private static async Task<Dictionary<string, string>?> ReadOptionalAsync(HttpContext http)
    {
        if (http.Request.ContentLength is null or 0 || http.Request.ContentType?.Contains("json") != true) return null;
        try
        {
            using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: http.RequestAborted);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                ? doc.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String).ToDictionary(p => p.Name, p => p.Value.GetString()!, StringComparer.OrdinalIgnoreCase)
                : null;
        }
        catch (JsonException) { return null; }
    }
}
