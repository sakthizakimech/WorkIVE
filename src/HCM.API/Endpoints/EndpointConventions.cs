using System.Reflection;
using System.Text.Json;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Infrastructure.Identity;
using MediatR;
using Microsoft.Extensions.Options;

namespace HCM.API.Endpoints;

/// <summary>
/// Maps a route to one application request type. Authorization, tenancy, module gating, validation and transactions run in the
/// MediatR pipeline; the endpoint only binds, dispatches and shapes the response (204 for commands without a result, file
/// results for <see cref="FileDto"/>, JSON otherwise).
/// </summary>
public static class EndpointConventions
{
    public static RouteHandlerBuilder Get<TRequest>(this IEndpointRouteBuilder app, string pattern) where TRequest : IBaseRequest =>
        Configure<TRequest>(app.MapGet(pattern, Dispatch<TRequest>));

    public static RouteHandlerBuilder Post<TRequest>(this IEndpointRouteBuilder app, string pattern) where TRequest : IBaseRequest =>
        Configure<TRequest>(app.MapPost(pattern, Dispatch<TRequest>));

    public static RouteHandlerBuilder Put<TRequest>(this IEndpointRouteBuilder app, string pattern) where TRequest : IBaseRequest =>
        Configure<TRequest>(app.MapPut(pattern, Dispatch<TRequest>));

    public static RouteHandlerBuilder Patch<TRequest>(this IEndpointRouteBuilder app, string pattern) where TRequest : IBaseRequest =>
        Configure<TRequest>(app.MapPatch(pattern, Dispatch<TRequest>));

    public static RouteHandlerBuilder Delete<TRequest>(this IEndpointRouteBuilder app, string pattern) where TRequest : IBaseRequest =>
        Configure<TRequest>(app.MapDelete(pattern, Dispatch<TRequest>));

    private static readonly HashSet<string> UsedNames = new(StringComparer.Ordinal);

    private static RouteHandlerBuilder Configure<TRequest>(RouteHandlerBuilder builder)
    {
        var type = typeof(TRequest);
        // A request may be reachable on several routes (e.g. by id or by subject): the first keeps the plain name.
        var name = type.Name;
        lock (UsedNames) for (var n = 2; !UsedNames.Add(name); n++) name = type.Name + n;
        builder.WithName(name);
        if (type.GetCustomAttribute<AllowAnonymousRequestAttribute>() is not null) builder.AllowAnonymous();
        var response = ResponseType(type);
        if (response == typeof(FileDto)) builder.Produces(StatusCodes.Status200OK, contentType: "application/octet-stream");
        else if (response is null) builder.Produces(StatusCodes.Status204NoContent);
        else builder.Produces(StatusCodes.Status200OK, response);
        builder.ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound);
        return builder;
    }

    private static async Task<IResult> Dispatch<TRequest>(HttpContext http, ISender sender, IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json, CancellationToken ct)
        where TRequest : IBaseRequest
    {
        EnsureApiKeyScope(http, typeof(TRequest));
        var request = await RequestBinder.BindAsync<TRequest>(http, json.Value.SerializerOptions);
        var result = await sender.Send(request, ct);
        return result switch
        {
            FileDto file => Results.File(file.Content, file.ContentType, file.FileName),
            Unit => Results.NoContent(),
            null when ResponseType(typeof(TRequest)) is null => Results.NoContent(),
            _ => Results.Json(result, json.Value.SerializerOptions)
        };
    }

    private static Type? ResponseType(Type requestType) =>
        requestType.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>))?.GetGenericArguments()[0];

    /// <summary>API keys may only call operations whose required permissions are all within the key's scopes.</summary>
    private static void EnsureApiKeyScope(HttpContext http, Type requestType)
    {
        if (http.User.FindFirst(HcmClaims.ApiKey) is null) return;
        var required = requestType.GetCustomAttributes<RequirePermissionAttribute>().ToList();
        if (required.Count == 0) throw new HCM.Domain.Common.ForbiddenException("This operation is not available to API keys.");
        var scopes = http.User.FindAll(ApiKeyAuthentication.ScopeClaim).Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
        foreach (var attr in required)
            if (!attr.Permissions.Any(scopes.Contains))
                throw new HCM.Domain.Common.ForbiddenException($"The API key lacks the scope {string.Join(" or ", attr.Permissions)}.");
    }
}
