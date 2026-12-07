using System.Diagnostics;
using System.Reflection;
using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using MediatR;
using Microsoft.Extensions.Logging;

namespace HCM.Application.Common.Behaviors;

public sealed class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger, ICurrentUser user, ITenantContext tenant)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        var name = typeof(TRequest).Name;
        var sw = Stopwatch.StartNew();
        try
        {
            var response = await next(ct);
            sw.Stop();
            if (sw.ElapsedMilliseconds > 500)
                logger.LogWarning("Slow request {Request} took {Elapsed} ms (tenant {TenantId}, user {UserId})", name, sw.ElapsedMilliseconds, tenant.TenantId, user.UserId);
            else
                logger.LogDebug("Handled {Request} in {Elapsed} ms", name, sw.ElapsedMilliseconds);
            return response;
        }
        catch (DomainException ex)
        {
            logger.LogInformation("Request {Request} rejected: {Code} {Message}", name, ex.Code, ex.Message);
            throw;
        }
        catch (Exception ex) when (ex is not ValidationException and not UnauthorizedAccessException)
        {
            logger.LogError(ex, "Request {Request} failed (tenant {TenantId}, user {UserId})", name, tenant.TenantId, user.UserId);
            throw;
        }
    }
}

public sealed class TenantBehavior<TRequest, TResponse>(ITenantContext tenant) : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    private static readonly bool AllowsNoTenant =
        typeof(TRequest).GetCustomAttribute<AllowWithoutTenantAttribute>() is not null ||
        typeof(TRequest).GetCustomAttribute<RequirePlatformAdminAttribute>() is not null ||
        typeof(TRequest).GetCustomAttribute<AllowAnonymousRequestAttribute>() is not null;

    public Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        if (!AllowsNoTenant && tenant.TenantId is null)
            throw new DomainException("A tenant context is required for this operation.", "tenant_required");
        return next(ct);
    }
}

public sealed class AuthorizationBehavior<TRequest, TResponse>(ICurrentUser user, IAccessService access) : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    private static readonly RequirePermissionAttribute[] Required = typeof(TRequest).GetCustomAttributes<RequirePermissionAttribute>().ToArray();
    private static readonly bool Anonymous = typeof(TRequest).GetCustomAttribute<AllowAnonymousRequestAttribute>() is not null;
    private static readonly bool PlatformOnly = typeof(TRequest).GetCustomAttribute<RequirePlatformAdminAttribute>() is not null;

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        if (Anonymous) return await next(ct);
        if (!user.IsAuthenticated) throw new UnauthorizedAccessException("Authentication required.");
        if (PlatformOnly && !user.IsPlatformAdmin) throw new ForbiddenException("Platform administrator access required.");
        foreach (var attr in Required)
        {
            var ok = false;
            foreach (var p in attr.Permissions)
                if (await access.HasPermissionAsync(p, ct)) { ok = true; break; }
            if (!ok) throw new ForbiddenException($"Missing permission: {string.Join(" or ", attr.Permissions)}.");
        }
        return await next(ct);
    }
}

public sealed class FeatureGateBehavior<TRequest, TResponse>(IFeatureGate gate) : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    private static readonly string? Module = typeof(TRequest).GetCustomAttribute<RequireModuleAttribute>()?.Module;

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        if (Module is not null && !await gate.IsModuleEnabledAsync(Module, ct))
            throw new ForbiddenException($"The '{Module}' module is not included in your subscription plan.");
        return await next(ct);
    }
}

public sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators) : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        if (!validators.Any()) return await next(ct);
        var context = new ValidationContext<TRequest>(request);
        var results = await Task.WhenAll(validators.Select(v => v.ValidateAsync(context, ct)));
        var failures = results.SelectMany(r => r.Errors).Where(f => f is not null).ToList();
        if (failures.Count > 0) throw new ValidationException(failures);
        return await next(ct);
    }
}

/// <summary>Wraps commands in a database transaction and commits the unit of work (dispatching domain events).</summary>
public sealed class TransactionBehavior<TRequest, TResponse>(IUnitOfWork uow) : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    private static readonly bool IsCommand = typeof(ICommandBase).IsAssignableFrom(typeof(TRequest));

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        if (!IsCommand || uow.HasActiveTransaction) return await next(ct);
        await uow.BeginTransactionAsync(ct);
        try
        {
            var response = await next(ct);
            await uow.SaveChangesAsync(ct);
            await uow.CommitTransactionAsync(ct);
            return response;
        }
        catch
        {
            await uow.RollbackTransactionAsync(ct);
            throw;
        }
    }
}
