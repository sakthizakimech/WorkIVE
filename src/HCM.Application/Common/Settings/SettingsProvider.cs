using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using HCM.Application.Common.Abstractions;
using HCM.Domain.Configuration;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Common.Settings;

/// <summary>Targets for resolving a setting; any unset level is skipped.</summary>
public sealed record SettingContext(
    string? CountryCode = null, Guid? LegalEntityId = null, Guid? BranchId = null, Guid? DepartmentId = null, Guid? EmployeeId = null, DateOnly? AsOf = null)
{
    public static readonly SettingContext TenantLevel = new();
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class SettingKeyAttribute(string key) : Attribute
{
    public string Key { get; } = key;
}

public interface ISettingsResolver
{
    /// <summary>Resolves raw JSON by walking System → Plan → Tenant → Country → LegalEntity → Branch → Department → Employee.
    /// Objects are deep-merged so higher scopes can override individual properties.</summary>
    Task<string?> ResolveJsonAsync(string key, SettingContext context, CancellationToken ct);
    Task<T> GetAsync<T>(string key, SettingContext context, CancellationToken ct) where T : new();
    Task InvalidateAsync(string? key = null, CancellationToken ct = default);
}

public interface ISettingsProvider<T> where T : new()
{
    Task<T> GetAsync(SettingContext? context = null, CancellationToken ct = default);
}

public sealed class SettingsProvider<T>(ISettingsResolver resolver) : ISettingsProvider<T> where T : new()
{
    private static readonly string Key = typeof(T).GetCustomAttribute<SettingKeyAttribute>()?.Key
        ?? throw new InvalidOperationException($"{typeof(T).Name} is missing [SettingKey].");

    public Task<T> GetAsync(SettingContext? context = null, CancellationToken ct = default) =>
        resolver.GetAsync<T>(Key, context ?? SettingContext.TenantLevel, ct);
}

public sealed class SettingsResolver(IReadStore db, ITenantContext tenant, ICacheService cache, IClock clock) : ISettingsResolver
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record CachedValue(SettingScope Scope, string ScopeValue, string ValueJson, DateOnly From, DateOnly? To);

    public async Task<string?> ResolveJsonAsync(string key, SettingContext context, CancellationToken ct)
    {
        var tenantId = tenant.TenantId;
        var values = await cache.GetOrCreateAsync($"t:{tenantId}:settings:{key}", async c =>
        {
            var definition = await db.Query<SettingDefinition>().Where(d => d.Key == key).Select(d => d.DefaultValueJson).FirstOrDefaultAsync(c);
            var rows = await db.Query<SettingValue>().Where(v => v.Key == key && (v.TenantId == null || v.TenantId == tenantId))
                .Select(v => new CachedValue(v.Scope, v.ScopeValue, v.ValueJson, v.EffectiveFrom, v.EffectiveTo)).ToListAsync(c);
            if (definition is not null) rows.Insert(0, new CachedValue(SettingScope.System, "__default", definition, DateOnly.MinValue, null));
            return rows;
        }, TimeSpan.FromMinutes(10), ct);

        var asOf = context.AsOf ?? DateOnly.FromDateTime(clock.UtcNow);
        var targets = new (SettingScope Scope, string? Value)[]
        {
            (SettingScope.System, "__default"),
            (SettingScope.System, string.Empty),
            (SettingScope.Plan, tenant.PlanCode),
            (SettingScope.Tenant, string.Empty),
            (SettingScope.Country, context.CountryCode),
            (SettingScope.LegalEntity, context.LegalEntityId?.ToString()),
            (SettingScope.Branch, context.BranchId?.ToString()),
            (SettingScope.Department, context.DepartmentId?.ToString()),
            (SettingScope.Employee, context.EmployeeId?.ToString())
        };

        JsonNode? merged = null;
        foreach (var (scope, value) in targets)
        {
            if (value is null) continue;
            var match = values.Where(v => v.Scope == scope && string.Equals(v.ScopeValue, value, StringComparison.OrdinalIgnoreCase)
                                          && v.From <= asOf && (v.To is null || v.To >= asOf))
                .OrderByDescending(v => v.From).FirstOrDefault();
            if (match is null) continue;
            var node = JsonNode.Parse(match.ValueJson);
            merged = Merge(merged, node);
        }
        return merged?.ToJsonString();
    }

    public async Task<T> GetAsync<T>(string key, SettingContext context, CancellationToken ct) where T : new()
    {
        var json = await ResolveJsonAsync(key, context, ct);
        if (string.IsNullOrWhiteSpace(json) || json == "null") return new T();
        // Merge over defaults declared by the C# type so missing properties keep code defaults.
        var defaults = JsonSerializer.SerializeToNode(new T(), Json);
        var combined = Merge(defaults, JsonNode.Parse(json));
        return combined.Deserialize<T>(Json) ?? new T();
    }

    public Task InvalidateAsync(string? key = null, CancellationToken ct = default) =>
        key is null ? cache.RemoveByPrefixAsync($"t:{tenant.TenantId}:settings:", ct) : cache.RemoveAsync($"t:{tenant.TenantId}:settings:{key}", ct);

    /// <summary>Deep merge: objects merge recursively, everything else is replaced.</summary>
    public static JsonNode? Merge(JsonNode? baseNode, JsonNode? overlay)
    {
        if (overlay is null) return baseNode?.DeepClone();
        if (baseNode is JsonObject bo && overlay is JsonObject oo)
        {
            var result = (JsonObject)bo.DeepClone();
            foreach (var (k, v) in oo)
                result[k] = result.TryGetPropertyValue(k, out var existing) ? Merge(existing, v) : v?.DeepClone();
            return result;
        }
        return overlay.DeepClone();
    }
}
