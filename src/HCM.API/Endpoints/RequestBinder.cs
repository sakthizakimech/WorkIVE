using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using HCM.Domain.Common;

namespace HCM.API.Endpoints;

/// <summary>
/// Builds an application request record from the HTTP request: JSON body (or multipart form), then query string, then route values
/// (route values win). Complex query parameters are bound from flattened keys (e.g. ?page=2&amp;status=Active binds Page.Page and Filter.Status).
/// A multipart file fills FileName/ContentType/Content properties. IpAddress/UserAgent properties are always set from the connection.
/// </summary>
public static class RequestBinder
{
    public const long MaxUploadBytes = 25 * 1024 * 1024;
    private static readonly ConcurrentDictionary<Type, Dictionary<string, PropertyInfo>> Props = new();

    public static async Task<T> BindAsync<T>(HttpContext http, JsonSerializerOptions json)
    {
        var target = typeof(T);
        var props = PropertiesOf(target);
        var obj = await ReadBodyAsync(http, props, json);

        foreach (var (key, values) in http.Request.Query)
        {
            if (props.TryGetValue(key, out var p) && !IsComplex(p.PropertyType))
            {
                if (!obj.ContainsKey(p.Name)) obj[p.Name] = Convert(p.PropertyType, values.Where(v => v is not null).Select(v => v!).ToArray());
                continue;
            }
            // Flattened binding into complex parameters (PageRequest, filters).
            foreach (var complex in props.Values.Where(x => IsComplex(x.PropertyType)))
            {
                var inner = PropertiesOf(complex.PropertyType);
                if (!inner.TryGetValue(key, out var ip)) continue;
                if (obj[complex.Name] is not JsonObject nested) obj[complex.Name] = nested = new JsonObject();
                if (!nested.ContainsKey(ip.Name)) nested[ip.Name] = Convert(ip.PropertyType, values.Where(v => v is not null).Select(v => v!).ToArray());
            }
        }
        // Complex parameters must exist even when nothing was supplied (defaults of their own constructor apply).
        foreach (var complex in props.Values.Where(x => IsComplex(x.PropertyType) && !obj.ContainsKey(x.Name)))
            if (complex.PropertyType.GetConstructors().Any(c => c.GetParameters().All(p => p.HasDefaultValue))) obj[complex.Name] = new JsonObject();

        foreach (var (key, value) in http.Request.RouteValues)
            if (value is string s && props.TryGetValue(key, out var p)) obj[p.Name] = Convert(p.PropertyType, [s]);

        if (props.TryGetValue("IpAddress", out var ipProp) && ipProp.PropertyType == typeof(string))
            obj[ipProp.Name] = http.Connection.RemoteIpAddress?.ToString();
        if (props.TryGetValue("UserAgent", out var uaProp) && uaProp.PropertyType == typeof(string))
            obj[uaProp.Name] = http.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? (ua.Length > 500 ? ua[..500] : ua) : null;

        try
        {
            return obj.Deserialize<T>(json) ?? throw new DomainException("The request body is empty.", "invalid_request");
        }
        catch (JsonException ex)
        {
            throw new DomainException($"The request could not be read{(ex.Path is null ? "" : $" at '{ex.Path}'")}.", "invalid_request");
        }
    }

    private static async Task<JsonObject> ReadBodyAsync(HttpContext http, Dictionary<string, PropertyInfo> props, JsonSerializerOptions json)
    {
        var request = http.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsDelete(request.Method) && request.ContentLength is null or 0) return new JsonObject();
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(http.RequestAborted);
            var obj = new JsonObject();
            foreach (var (key, values) in form)
                if (props.TryGetValue(key, out var p)) obj[p.Name] = Convert(p.PropertyType, values.Where(v => v is not null).Select(v => v!).ToArray());
            var file = form.Files.FirstOrDefault();
            if (file is not null)
            {
                if (file.Length > MaxUploadBytes) throw new DomainException($"Files larger than {MaxUploadBytes / 1024 / 1024} MB are not accepted.", "file_too_large");
                using var ms = new MemoryStream();
                await file.CopyToAsync(ms, http.RequestAborted);
                if (props.ContainsKey("Content")) obj["Content"] = System.Convert.ToBase64String(ms.ToArray());
                if (props.ContainsKey("FileName") && !obj.ContainsKey("FileName")) obj["FileName"] = Path.GetFileName(file.FileName);
                if (props.ContainsKey("ContentType") && !obj.ContainsKey("ContentType")) obj["ContentType"] = file.ContentType;
            }
            return obj;
        }
        if (request.ContentLength is 0) return new JsonObject();
        try
        {
            var node = await JsonNode.ParseAsync(request.Body, cancellationToken: http.RequestAborted);
            return node as JsonObject ?? (node is null ? new JsonObject() : throw new DomainException("The request body must be a JSON object.", "invalid_request"));
        }
        catch (JsonException)
        {
            throw new DomainException("The request body is not valid JSON.", "invalid_request");
        }
    }

    private static Dictionary<string, PropertyInfo> PropertiesOf(Type t) => Props.GetOrAdd(t, type =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead).GroupBy(p => p.Name)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase));

    private static bool IsComplex(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        return t.IsClass && t != typeof(string) && !typeof(IEnumerable).IsAssignableFrom(t) && !typeof(JsonNode).IsAssignableFrom(t)
            && t.Namespace?.StartsWith("HCM.", StringComparison.Ordinal) == true && t.GetConstructors().Length > 0 && t != typeof(LocalizedText);
    }

    private static JsonNode? Convert(Type type, string[] values)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        if (t != typeof(string) && t.IsGenericType && typeof(IEnumerable).IsAssignableFrom(t))
        {
            var element = t.GetGenericArguments()[0];
            var parts = values.SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            return new JsonArray(parts.Select(v => Convert(element, [v])).ToArray());
        }
        var value = values.LastOrDefault();
        if (value is null || value.Length == 0 && t != typeof(string)) return null;
        if (t == typeof(bool)) return bool.TryParse(value, out var b) ? JsonValue.Create(b) : JsonValue.Create(value == "1");
        return JsonValue.Create(value);
    }
}
