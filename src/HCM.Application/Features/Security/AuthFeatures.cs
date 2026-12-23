using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Domain.Configuration;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Security;

[AllowAnonymousRequest, AllowWithoutTenant]
public sealed record LoginCommand(string? Tenant, string Email, string Password, string? IpAddress, string? UserAgent) : ICommand<LoginResult>;

public sealed class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(256);
    }
}

internal sealed class LoginHandler(IAuthService auth) : IRequestHandler<LoginCommand, LoginResult>
{
    public Task<LoginResult> Handle(LoginCommand c, CancellationToken ct) => auth.LoginAsync(c.Tenant, c.Email.Trim(), c.Password, c.IpAddress, c.UserAgent, ct);
}

[AllowAnonymousRequest, AllowWithoutTenant]
public sealed record VerifyMfaCommand(string ChallengeToken, string Code, bool IsRecoveryCode, string? IpAddress, string? UserAgent) : ICommand<LoginResult>;

internal sealed class VerifyMfaHandler(IAuthService auth) : IRequestHandler<VerifyMfaCommand, LoginResult>
{
    public Task<LoginResult> Handle(VerifyMfaCommand c, CancellationToken ct) => auth.VerifyMfaAsync(c.ChallengeToken, c.Code.Replace(" ", ""), c.IsRecoveryCode, c.IpAddress, c.UserAgent, ct);
}

[AllowAnonymousRequest, AllowWithoutTenant]
public sealed record ExternalLoginCommand(string Provider, string IdToken, string? Tenant, string? IpAddress, string? UserAgent) : ICommand<LoginResult>;

internal sealed class ExternalLoginHandler(IAuthService auth) : IRequestHandler<ExternalLoginCommand, LoginResult>
{
    public Task<LoginResult> Handle(ExternalLoginCommand c, CancellationToken ct) => auth.ExternalLoginAsync(c.Provider, c.IdToken, c.Tenant, c.IpAddress, c.UserAgent, ct);
}

[AllowAnonymousRequest, AllowWithoutTenant]
public sealed record RefreshTokenCommand(string RefreshToken, string? IpAddress) : ICommand<LoginResult>;

internal sealed class RefreshTokenHandler(IAuthService auth) : IRequestHandler<RefreshTokenCommand, LoginResult>
{
    public Task<LoginResult> Handle(RefreshTokenCommand c, CancellationToken ct) => auth.RefreshAsync(c.RefreshToken, c.IpAddress, ct);
}

[AllowAnonymousRequest, AllowWithoutTenant]
public sealed record LogoutCommand(string RefreshToken) : ICommand;

internal sealed class LogoutHandler(IAuthService auth) : IRequestHandler<LogoutCommand>
{
    public Task Handle(LogoutCommand c, CancellationToken ct) => auth.LogoutAsync(c.RefreshToken, ct);
}

[Authenticated, AllowWithoutTenant]
public sealed record SwitchTenantCommand(Guid TenantId) : ICommand<AuthTokens>;

internal sealed class SwitchTenantHandler(IAuthService auth, ICurrentUser user) : IRequestHandler<SwitchTenantCommand, AuthTokens>
{
    public Task<AuthTokens> Handle(SwitchTenantCommand c, CancellationToken ct) => auth.SwitchTenantAsync(user.RequireUserId(), c.TenantId, ct);
}

[AllowAnonymousRequest, AllowWithoutTenant]
public sealed record ForgotPasswordCommand(string? Tenant, string Email) : ICommand;

internal sealed class ForgotPasswordHandler(IAuthService auth) : IRequestHandler<ForgotPasswordCommand>
{
    // Always succeeds to avoid account enumeration.
    public Task Handle(ForgotPasswordCommand c, CancellationToken ct) => auth.RequestPasswordResetAsync(c.Tenant, c.Email.Trim(), ct);
}

[AllowAnonymousRequest, AllowWithoutTenant]
public sealed record ResetPasswordCommand(string? Tenant, string Email, string Token, string NewPassword) : ICommand;

internal sealed class ResetPasswordHandler(IAuthService auth) : IRequestHandler<ResetPasswordCommand>
{
    public Task Handle(ResetPasswordCommand c, CancellationToken ct) => auth.ResetPasswordAsync(c.Tenant, c.Email.Trim(), c.Token, c.NewPassword, ct);
}

[Authenticated]
public sealed record ChangePasswordCommand(string CurrentPassword, string NewPassword) : ICommand;

public sealed class ChangePasswordValidator : AbstractValidator<ChangePasswordCommand>
{
    public ChangePasswordValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty();
        RuleFor(x => x.NewPassword).NotEmpty().MinimumLength(8).NotEqual(x => x.CurrentPassword).WithMessage("New password must differ from the current one.");
    }
}

internal sealed class ChangePasswordHandler(IAuthService auth, ICurrentUser user, ISettingsProvider<SecuritySettings> settings) : IRequestHandler<ChangePasswordCommand>
{
    public async Task Handle(ChangePasswordCommand c, CancellationToken ct)
    {
        var policy = await settings.GetAsync(null, ct);
        PasswordPolicy.Ensure(c.NewPassword, policy);
        await auth.ChangePasswordAsync(user.RequireUserId(), c.CurrentPassword, c.NewPassword, ct);
    }
}

public static class PasswordPolicy
{
    public static void Ensure(string password, SecuritySettings s)
    {
        var errors = new List<string>();
        if (password.Length < s.PasswordMinLength) errors.Add($"at least {s.PasswordMinLength} characters");
        if (s.RequireUppercase && !password.Any(char.IsUpper)) errors.Add("an uppercase letter");
        if (s.RequireDigit && !password.Any(char.IsDigit)) errors.Add("a digit");
        if (s.RequireSymbol && password.All(char.IsLetterOrDigit)) errors.Add("a symbol");
        if (errors.Count > 0) throw new Domain.Common.DomainException($"Password must contain {string.Join(", ", errors)}.", "weak_password");
    }
}

[Authenticated, AllowWithoutTenant]
public sealed record BeginMfaSetupCommand : ICommand<MfaSetup>;

internal sealed class BeginMfaSetupHandler(IAuthService auth, ICurrentUser user) : IRequestHandler<BeginMfaSetupCommand, MfaSetup>
{
    public Task<MfaSetup> Handle(BeginMfaSetupCommand c, CancellationToken ct) => auth.BeginMfaSetupAsync(user.RequireUserId(), ct);
}

[Authenticated, AllowWithoutTenant]
public sealed record EnableMfaCommand(string Code) : ICommand<IReadOnlyList<string>>;

internal sealed class EnableMfaHandler(IAuthService auth, ICurrentUser user) : IRequestHandler<EnableMfaCommand, IReadOnlyList<string>>
{
    public Task<IReadOnlyList<string>> Handle(EnableMfaCommand c, CancellationToken ct) => auth.EnableMfaAsync(user.RequireUserId(), c.Code.Replace(" ", ""), ct);
}

[Authenticated, AllowWithoutTenant]
public sealed record DisableMfaCommand(string Password) : ICommand;

internal sealed class DisableMfaHandler(IAuthService auth, ICurrentUser user, ISettingsProvider<SecuritySettings> settings) : IRequestHandler<DisableMfaCommand>
{
    public async Task Handle(DisableMfaCommand c, CancellationToken ct)
    {
        var policy = await settings.GetAsync(null, ct);
        if (policy.RequireMfa) throw new Domain.Common.DomainException("Your organization requires multi-factor authentication.", "mfa_required");
        await auth.DisableMfaAsync(user.RequireUserId(), c.Password, ct);
    }
}

// ---------- Session bootstrap ----------

public sealed record MenuNode(Guid Id, string Key, string Label, string Icon, string? AccentColor, string? Route, int Order, bool ShowInMobileTabBar, IReadOnlyList<MenuNode> Children);

public sealed record MeDto(Guid UserId, string Email, string DisplayName, Guid? EmployeeId, string Culture, string TimeZone, bool IsTenantAdmin, bool IsPlatformAdmin,
    Guid? TenantId, string? TenantName, string? PlanCode, IReadOnlyCollection<string> Permissions, IReadOnlyCollection<string> Modules, IReadOnlyCollection<string> Features,
    IReadOnlyList<MenuNode> Menu, Domain.Tenancy.Branding? Branding, IReadOnlyCollection<string> UnmaskedFields);

/// <summary>Everything the SPA needs after login: identity, permissions, modules/features, menu and branding.</summary>
[Authenticated, AllowWithoutTenant]
public sealed record GetMeQuery : IQuery<MeDto>;

internal sealed class GetMeHandler(ICurrentUser user, ITenantContext tenant, IAccessService access, IFeatureGate features, IReadStore db) : IRequestHandler<GetMeQuery, MeDto>
{
    private const string SelfServiceMenu = "me";

    public async Task<MeDto> Handle(GetMeQuery q, CancellationToken ct)
    {
        var userId = user.RequireUserId();
        if (tenant.TenantId is not { } tenantId)
            return new MeDto(userId, user.Email ?? "", user.UserName ?? "", null, user.Culture, user.TimeZone, false, user.IsPlatformAdmin, null, null, null,
                user.IsPlatformAdmin ? Permissions.All.Where(p => Permissions.IsPlatformPermission(p.Code)).Select(p => p.Code).ToList() : [], [], [], [], null, []);

        var acc = await access.GetAsync(ct);
        var entitlements = await features.GetEntitlementsAsync(ct);
        var modules = entitlements?.Modules ?? [];
        var t = await db.Query<Domain.Tenancy.Tenant>().FirstAsync(x => x.Id == tenantId, ct);
        var items = await db.Query<MenuItem>().OrderBy(m => m.Order).ToListAsync(ct);
        var perms = acc.PermissionCodes.ToHashSet();
        bool Allowed(MenuItem m) => m.IsVisible
            // The platform area opens for the operator only, not for a customer's administrator.
            && (user.IsPlatformAdmin || m.RequiredPermission?.StartsWith("Platform.", StringComparison.Ordinal) != true)
            && (m.RequiredPermission is null || acc.IsTenantAdmin || perms.Contains(m.RequiredPermission))
            && (m.RequiredModule is null || modules.Contains(m.RequiredModule))
            && (m.CountryCodes.Count == 0 || acc.CountryCode is null || m.CountryCodes.Contains(acc.CountryCode))
            // Self-service needs an employee record: administrators and service users without one do not see it.
            && !(acc.EmployeeId is null && (m.Key == SelfServiceMenu || m.ParentKey == SelfServiceMenu));
        // Tenant overrides (TenantId set) replace system rows (TenantId null) with the same key.
        var effective = items.GroupBy(m => m.Key).Select(g => g.OrderByDescending(m => m.TenantId.HasValue).First()).Where(Allowed).ToList();
        List<MenuNode> Build(string? parent) => effective.Where(m => m.ParentKey == parent).OrderBy(m => m.Order)
            .Select(m => new MenuNode(m.Id, m.Key, m.Label.Resolve(user.Culture), m.Icon, m.AccentColor, m.Route, m.Order, m.ShowInMobileTabBar, Build(m.Key)))
            .Where(n => n.Route is not null || n.Children.Count > 0).ToList();

        return new MeDto(userId, user.Email ?? "", user.UserName ?? "", user.EmployeeId, user.Culture, user.TimeZone, acc.IsTenantAdmin, user.IsPlatformAdmin, tenantId, t.Name,
            entitlements?.PlanCode, acc.PermissionCodes, modules, entitlements?.Features ?? [], Build(null), t.Branding, acc.UnmaskedFields);
    }
}
