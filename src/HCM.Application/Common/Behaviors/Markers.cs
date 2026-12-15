namespace HCM.Application.Common.Behaviors;

/// <summary>Requests implementing ICommand run inside a transaction and save changes.</summary>
public interface ICommandBase;
public interface ICommand<out TResponse> : MediatR.IRequest<TResponse>, ICommandBase;
public interface ICommand : MediatR.IRequest, ICommandBase;
public interface IQuery<out TResponse> : MediatR.IRequest<TResponse>;

/// <summary>Requires one of the listed permissions (Module.Entity.Action).</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class RequirePermissionAttribute(params string[] permissions) : Attribute
{
    public string[] Permissions { get; } = permissions;
}

/// <summary>Requires the tenant's plan to include a module.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class RequireModuleAttribute(string module) : Attribute
{
    public string Module { get; } = module;
}

/// <summary>Request may run without a tenant (platform/onboarding/anonymous).</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AllowWithoutTenantAttribute : Attribute;

/// <summary>Only authenticated users are required; no specific permission.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AuthenticatedAttribute : Attribute;

/// <summary>Anonymous request (login, onboarding sign-up).</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AllowAnonymousRequestAttribute : Attribute;

/// <summary>Platform super-admin only.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class RequirePlatformAdminAttribute : Attribute;
