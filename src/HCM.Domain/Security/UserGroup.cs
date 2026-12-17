using HCM.Domain.Common;

namespace HCM.Domain.Security;

/// <summary>Row-level visibility granted with a group membership.</summary>
/// <summary>
/// Which employees a group membership reaches. Department, LegalEntity, Region and Dimension include everything below the chosen units;
/// Team is direct and dotted-line reports, TeamAllLevels the whole reporting tree below the member.
/// </summary>
public enum DataScope { Own = 0, Team = 1, Department = 2, LegalEntity = 3, Country = 4, All = 5, TeamAllLevels = 6, Region = 7, Dimension = 8 }

public sealed class GroupPermission : TenantEntity
{
    private GroupPermission() { }
    internal GroupPermission(Guid tenantId, string code) { TenantId = tenantId; PermissionCode = code; }
    public Guid UserGroupId { get; private set; }
    public string PermissionCode { get; private set; } = default!;
}

public sealed class UserGroupMember : TenantEntity
{
    private UserGroupMember() { }
    internal UserGroupMember(Guid tenantId, Guid userId, DataScope scope, string? scopeValue)
    {
        TenantId = tenantId; UserId = userId; DataScope = scope; ScopeValue = Normalize(scopeValue);
    }
    public Guid UserGroupId { get; private set; }
    public Guid UserId { get; private set; }
    public DataScope DataScope { get; private set; }
    /// <summary>
    /// Optional scope targets, comma-separated (department, legal entity, region or dimension-value ids; country codes).
    /// Empty = the member's own unit.
    /// </summary>
    public string? ScopeValue { get; private set; }
    internal void ChangeScope(DataScope scope, string? value) { DataScope = scope; ScopeValue = Normalize(value); }

    public IReadOnlyList<string> ScopeValues => Split(ScopeValue);

    public static IReadOnlyList<string> Split(string? value) =>
        string.IsNullOrWhiteSpace(value) ? [] : value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    internal static string? Normalize(string? value) => Split(value) is { Count: > 0 } list ? string.Join(",", list) : null;
}

/// <summary>Permissions are granted to groups; users join groups (many-to-many) with a data scope per membership.</summary>
public sealed class UserGroup : TenantEntity, IAggregateRoot
{
    private readonly List<GroupPermission> _permissions = [];
    private readonly List<UserGroupMember> _members = [];
    private UserGroup() { }

    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public string? Description { get; private set; }
    public DataScope DefaultScope { get; private set; }
    public bool IsSystem { get; private set; }
    /// <summary>Fields this group may see unmasked (e.g. "salary", "bank", "nationalId").</summary>
    public List<string> UnmaskedFields { get; private set; } = [];
    public IReadOnlyCollection<GroupPermission> Permissions => _permissions.AsReadOnly();
    public IReadOnlyCollection<UserGroupMember> Members => _members.AsReadOnly();

    public static UserGroup Create(Guid tenantId, string code, LocalizedText name, DataScope defaultScope, string? description = null, bool isSystem = false) =>
        new() { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 50).ToUpperInvariant(), Name = name, DefaultScope = defaultScope, Description = description, IsSystem = isSystem };

    public void Update(LocalizedText name, string? description, DataScope defaultScope, IEnumerable<string> unmaskedFields)
    {
        Name = name;
        Description = description;
        DefaultScope = defaultScope;
        UnmaskedFields = unmaskedFields.Distinct().ToList();
    }

    public void SetPermissions(IEnumerable<string> codes)
    {
        var list = codes.Distinct().ToList();
        var unknown = list.Where(c => !Security.Permissions.Exists(c)).ToList();
        Rule.Ensure(unknown.Count == 0, "unknown_permission", $"Unknown permissions: {string.Join(", ", unknown)}");
        Rule.Ensure(list.All(c => !Security.Permissions.IsPlatformPermission(c)), "platform_permission", "Platform permissions cannot be granted to tenant groups.");
        _permissions.Clear();
        foreach (var code in list) _permissions.Add(new GroupPermission(TenantId, code));
    }

    /// <summary>Adds permissions, keeping the ones the group already has.</summary>
    public void GrantPermissions(IEnumerable<string> codes) => SetPermissions(_permissions.Select(p => p.PermissionCode).Concat(codes));

    public void AddMember(Guid userId, DataScope? scope = null, string? scopeValue = null)
    {
        var existing = _members.FirstOrDefault(m => m.UserId == userId);
        if (existing is not null) { existing.ChangeScope(scope ?? DefaultScope, scopeValue); return; }
        _members.Add(new UserGroupMember(TenantId, userId, scope ?? DefaultScope, scopeValue));
    }

    public void RemoveMember(Guid userId) => _members.RemoveAll(m => m.UserId == userId);
    public bool HasPermission(string code) => _permissions.Any(p => p.PermissionCode == code);
}

/// <summary>Hashed API key for machine access (integrations, biometric devices).</summary>
public sealed class ApiKey : TenantEntity, IAggregateRoot
{
    private ApiKey() { }
    public string Name { get; private set; } = default!;
    public string Prefix { get; private set; } = default!;
    public string KeyHash { get; private set; } = default!;
    public List<string> Scopes { get; private set; } = [];
    public DateTime? ExpiresAt { get; private set; }
    public DateTime? LastUsedAt { get; private set; }
    public bool IsRevoked { get; private set; }

    public static ApiKey Create(Guid tenantId, string name, string prefix, string keyHash, IEnumerable<string> scopes, DateTime? expiresAt) =>
        new() { TenantId = tenantId, Name = Guard.NotEmpty(name, nameof(name)), Prefix = prefix, KeyHash = keyHash, Scopes = scopes.ToList(), ExpiresAt = expiresAt };

    public bool IsValid(DateTime now) => !IsRevoked && (ExpiresAt is null || ExpiresAt > now);
    public void Touch(DateTime now) => LastUsedAt = now;
    public void Revoke() => IsRevoked = true;
}

public sealed class LoginHistory : Entity, IAggregateRoot, INotAudited
{
    private LoginHistory() { }
    public Guid? TenantId { get; private set; }
    public Guid? UserId { get; private set; }
    public string UserName { get; private set; } = default!;
    public DateTime At { get; private set; }
    public string? IpAddress { get; private set; }
    public string? UserAgent { get; private set; }
    public bool Succeeded { get; private set; }
    public string? FailureReason { get; private set; }
    public string Method { get; private set; } = "password";

    public static LoginHistory Record(Guid? tenantId, Guid? userId, string userName, DateTime at, string? ip, string? userAgent, bool ok, string? failure, string method) =>
        new() { TenantId = tenantId, UserId = userId, UserName = userName, At = at, IpAddress = ip, UserAgent = userAgent?.Length > 500 ? userAgent[..500] : userAgent, Succeeded = ok, FailureReason = failure, Method = method };
}
