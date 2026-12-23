using FluentValidation;
using HCM.Domain.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HCM.API.Hosting;

/// <summary>Maps exceptions to RFC 7807 problem details with a stable machine-readable "code".</summary>
public sealed class ApiExceptionHandler(IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger, IHostEnvironment env) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        // EF Core wraps exceptions thrown while evaluating query parameters; report the domain error inside.
        while (exception is InvalidOperationException { InnerException: DomainException or NotFoundException or ForbiddenException or ConflictException } wrapped)
            exception = wrapped.InnerException!;
        var (status, code, title, errors) = exception switch
        {
            ValidationException v => (StatusCodes.Status400BadRequest, "validation_failed", "One or more fields are invalid.",
                v.Errors.GroupBy(e => Camel(e.PropertyName)).ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray())),
            NotFoundException nf => (StatusCodes.Status404NotFound, nf.Code, nf.Message, null),
            ForbiddenException f => (StatusCodes.Status403Forbidden, f.Code, f.Message, null),
            ConflictException c => (StatusCodes.Status409Conflict, c.Code, c.Message, null),
            DomainException d when d.Code == "tenant_required" => (StatusCodes.Status400BadRequest, d.Code, d.Message, null),
            DomainException { Code: "payment_signature_invalid" or "payment_amount_too_small" } p => (StatusCodes.Status400BadRequest, p.Code, p.Message, null),
            DomainException { Code: "payment_auth_failed" } p => (StatusCodes.Status401Unauthorized, p.Code, p.Message, null),
            DomainException { Code: "payment_provider_error" } p => (StatusCodes.Status500InternalServerError, p.Code, p.Message, null),
            DomainException d => (StatusCodes.Status422UnprocessableEntity, d.Code, d.Message, null),
            UnauthorizedAccessException u => (StatusCodes.Status401Unauthorized, "unauthorized", u.Message, null),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "concurrency_conflict", "The record was changed by someone else. Reload and try again.", null),
            BadHttpRequestException b => (b.StatusCode, "bad_request", b.Message, null),
            OperationCanceledException when http.RequestAborted.IsCancellationRequested => (499, "cancelled", "The request was cancelled.", null),
            _ => (StatusCodes.Status500InternalServerError, "server_error", "An unexpected error occurred.", (Dictionary<string, string[]>?)null)
        };
        if (status >= 500) logger.LogError(exception, "Unhandled exception for {Method} {Path}", http.Request.Method, http.Request.Path);
        http.Response.StatusCode = status;
        var details = new ProblemDetails { Status = status, Title = title, Type = $"https://docs.workive.io/errors/{code}" };
        details.Extensions["code"] = code;
        details.Extensions["traceId"] = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier;
        if (errors is not null) details.Extensions["errors"] = errors;
        if (status >= 500 && env.IsDevelopment()) details.Detail = exception.ToString();
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = details, Exception = exception });
    }

    private static string Camel(string name) =>
        string.Join('.', name.Split('.').Select(p => p.Length == 0 ? p : char.ToLowerInvariant(p[0]) + p[1..]));
}
