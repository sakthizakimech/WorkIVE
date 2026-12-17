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

/// <summary>Configuration that applies to the whole company: only users whose permission reaches every legal entity may change it.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class TenantWideAttribute : Attribute;

/// <summary>
/// A request about one legal entity (payroll run, company setup); the user's permission must reach that entity.
/// A null target means a company-wide item, which needs access to every legal entity.
/// </summary>
public interface ILegalEntityRequest
{
    Guid? TargetLegalEntityId { get; }
}

/// <summary>A request about one payroll run; the user's permission must reach the run's legal entity.</summary>
public interface IPayrollRunRequest
{
    Guid RunId { get; }
}

/// <summary>A request about a department (teams, positions); the user's permission must reach the department's legal entity.</summary>
public interface IDepartmentRequest
{
    Guid TargetDepartmentId { get; }
}
