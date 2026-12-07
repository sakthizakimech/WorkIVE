using HCM.Domain.Common;

namespace HCM.Domain.Configuration;

/// <summary>Configuration layers, lowest to highest precedence.</summary>
public enum SettingScope { System = 0, Plan = 1, Tenant = 2, Country = 3, LegalEntity = 4, Branch = 5, Department = 6, Employee = 7 }

/// <summary>Global setting catalog entry; JSON schema drives the admin UI.</summary>
public sealed class SettingDefinition : Entity, IAggregateRoot
{
    private SettingDefinition() { }
    public string Key { get; private set; } = default!;
    public string Category { get; private set; } = default!;
    public LocalizedText Label { get; private set; } = new();
    public LocalizedText? Description { get; private set; }
    public string JsonSchema { get; private set; } = "{}";
    public string DefaultValueJson { get; private set; } = "null";
    public SettingScope LowestScope { get; private set; } = SettingScope.Tenant;
    public SettingScope HighestScope { get; private set; } = SettingScope.Employee;
    public bool IsSensitive { get; private set; }
    public string? RequiredModule { get; private set; }

    public static SettingDefinition Create(string key, string category, LocalizedText label, string jsonSchema, string defaultValueJson,
        SettingScope lowest = SettingScope.Tenant, SettingScope highest = SettingScope.Employee, string? requiredModule = null, LocalizedText? description = null) =>
        new()
        {
            Key = Guard.NotEmpty(key, nameof(key), 200), Category = Guard.NotEmpty(category, nameof(category), 100), Label = label, JsonSchema = jsonSchema,
            DefaultValueJson = defaultValueJson, LowestScope = lowest, HighestScope = highest, RequiredModule = requiredModule, Description = description
        };

    public void Update(LocalizedText label, string jsonSchema, string defaultValueJson, SettingScope lowest, SettingScope highest)
    {
        Label = label; JsonSchema = jsonSchema; DefaultValueJson = defaultValueJson; LowestScope = lowest; HighestScope = highest;
    }

    public bool AllowsScope(SettingScope scope) => scope >= LowestScope && scope <= HighestScope || scope == SettingScope.System;
}

/// <summary>Effective-dated, versioned value of a setting at a scope. TenantId is null for System/Plan scopes.</summary>
public sealed class SettingValue : TenantOptionalEntity, IAggregateRoot, IEffectiveDated
{
    private SettingValue() { }
    public string Key { get; private set; } = default!;
    public SettingScope Scope { get; private set; }
    /// <summary>Scope target: plan code, country code, entity id... Empty for System/Tenant.</summary>
    public string ScopeValue { get; private set; } = string.Empty;
    public string ValueJson { get; private set; } = "null";
    public int Version { get; private set; } = 1;
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public string? ChangeNote { get; private set; }

    public static SettingValue Create(Guid? tenantId, string key, SettingScope scope, string scopeValue, string valueJson, DateOnly effectiveFrom, int version = 1, string? note = null)
    {
        Rule.Ensure(scope is SettingScope.System or SettingScope.Plan ? tenantId is null : tenantId is not null, "scope_tenant",
            "System and plan settings are global; other scopes require a tenant.");
        return new SettingValue { TenantId = tenantId, Key = key, Scope = scope, ScopeValue = scopeValue ?? string.Empty, ValueJson = valueJson, EffectiveFrom = effectiveFrom, Version = version, ChangeNote = note };
    }

    public void Close(DateOnly lastDay) => EffectiveTo = lastDay < EffectiveFrom ? EffectiveFrom : lastDay;
}
