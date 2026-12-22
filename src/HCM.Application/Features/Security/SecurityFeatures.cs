using System.Security.Cryptography;
using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Security;

// ======================= Users =======================

public sealed record UserGroupMembershipDto(Guid GroupId, string GroupCode, string GroupName, DataScope Scope, string? ScopeValue);
public sealed record UserDetailDto(UserListItem User, string? EmployeeNumber, IReadOnlyList<UserGroupMembershipDto> Groups);

[RequirePermission(Permissions.Security.UsersView)]
public sealed record ListUsersQuery(string? Search, bool? Active, int Page = 1, int PageSize = 25) : IQuery<PagedResult<UserListItem>>;

internal sealed class ListUsersHandler(IUserAdminService users) : IRequestHandler<ListUsersQuery, PagedResult<UserListItem>>
{
    public Task<PagedResult<UserListItem>> Handle(ListUsersQuery q, CancellationToken ct) => users.SearchAsync(q.Search, q.Active, Math.Max(1, q.Page), Math.Clamp(q.PageSize, 1, 200), ct);
}

[RequirePermission(Permissions.Security.UsersView)]
public sealed record GetUserQuery(Guid UserId) : IQuery<UserDetailDto>;

internal sealed class GetUserHandler(IUserAdminService users, IReadStore db, ICurrentUser current) : IRequestHandler<GetUserQuery, UserDetailDto>
{
    public async Task<UserDetailDto> Handle(GetUserQuery q, CancellationToken ct)
    {
        var u = await users.GetAsync(q.UserId, ct) ?? throw new NotFoundException("User", q.UserId);
        var number = u.EmployeeId is null ? null : await db.Query<Employee>().Where(e => e.Id == u.EmployeeId).Select(e => e.EmployeeNumber).FirstOrDefaultAsync(ct);
        var groups = await (from m in db.Query<UserGroupMember>()
                            join g in db.Query<UserGroup>() on m.UserGroupId equals g.Id
                            where m.UserId == q.UserId
                            select new { g.Id, g.Code, g.Name, m.DataScope, m.ScopeValue }).ToListAsync(ct);
        return new UserDetailDto(u, number, groups.Select(g => new UserGroupMembershipDto(g.Id, g.Code, g.Name.Resolve(current.Culture), g.DataScope, g.ScopeValue)).ToList());
    }
}

[RequirePermission(Permissions.Security.UsersManage)]
public sealed record CreateUserCommand(string Email, string DisplayName, Guid? EmployeeId, string Culture, string? Phone, bool IsTenantAdmin, IReadOnlyList<Guid> GroupIds,
    string? Password) : ICommand<CreatedUser>;

public sealed class CreateUserValidator : AbstractValidator<CreateUserCommand>
{
    public CreateUserValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Culture).NotEmpty().MaximumLength(10);
    }
}

internal sealed class CreateUserHandler(IIdentityService identity, IFeatureGate features, ITenantContext tenant, IRepository<UserGroup> groups, IRepository<Employee> employees,
    IUserDirectory directory) : IRequestHandler<CreateUserCommand, CreatedUser>
{
    public async Task<CreatedUser> Handle(CreateUserCommand c, CancellationToken ct)
    {
        await features.EnsureUserCapacityAsync(1, ct);
        Employee? employee = null;
        if (c.EmployeeId is { } empId)
        {
            employee = await employees.GetRequiredAsync(empId, ct);
            if (await directory.FindByEmployeeAsync(empId, ct) is not null) throw new ConflictException("This employee already has a user account.");
        }
        var created = await identity.CreateUserAsync(tenant.RequireTenantId(), c.Email.Trim().ToLowerInvariant(), c.DisplayName, c.EmployeeId, c.Culture, c.Phone, c.IsTenantAdmin, c.Password, ct);
        employee?.LinkUser(created.UserId);
        foreach (var gid in c.GroupIds.Distinct())
        {
            var g = await groups.FirstOrDefaultAsync(new AdHocSpecification<UserGroup>(x => x.Id == gid, false, nameof(UserGroup.Members)), ct) ?? throw new NotFoundException("UserGroup", gid);
            g.AddMember(created.UserId);
        }
        return created;
    }
}

[RequirePermission(Permissions.Security.UsersManage)]
public sealed record UpdateUserCommand(Guid UserId, string DisplayName, string? Phone, string Culture, string TimeZone, Guid? EmployeeId) : ICommand;

internal sealed class UpdateUserHandler(IIdentityService identity, IUserDirectory directory, IRepository<Employee> employees) : IRequestHandler<UpdateUserCommand>
{
    public async Task Handle(UpdateUserCommand c, CancellationToken ct)
    {
        var existing = await directory.GetAsync(c.UserId, ct) ?? throw new NotFoundException("User", c.UserId);
        await identity.UpdateProfileAsync(c.UserId, c.DisplayName, c.Phone, c.Culture, c.TimeZone, ct);
        if (existing.EmployeeId == c.EmployeeId) return;
        if (c.EmployeeId is { } newEmp)
        {
            var other = await directory.FindByEmployeeAsync(newEmp, ct);
            if (other is not null && other.UserId != c.UserId) throw new ConflictException("The employee is linked to another user.");
            (await employees.GetRequiredAsync(newEmp, ct)).LinkUser(c.UserId);
        }
        if (existing.EmployeeId is { } oldEmp) (await employees.GetRequiredAsync(oldEmp, ct)).LinkUser(null);
        await identity.LinkEmployeeAsync(c.UserId, c.EmployeeId, ct);
    }
}

public enum UserAdminAction { Activate, Deactivate, ResetPassword, RevokeSessions, Unlock, ResetMfa, GrantAdmin, RevokeAdmin }

[RequirePermission(Permissions.Security.UsersManage)]
public sealed record UserAdminActionCommand(Guid UserId, UserAdminAction Action) : ICommand<string?>;

internal sealed class UserAdminActionHandler(IIdentityService identity, IUserAdminService admin, ICurrentUser current, IFeatureGate features, IAccessService access, ITenantContext tenant)
    : IRequestHandler<UserAdminActionCommand, string?>
{
    public async Task<string?> Handle(UserAdminActionCommand c, CancellationToken ct)
    {
        if (c.UserId == current.UserId && c.Action is UserAdminAction.Deactivate or UserAdminAction.RevokeAdmin)
            throw new DomainException("You cannot deactivate or demote yourself.", "self_action");
        if (c.Action is UserAdminAction.GrantAdmin or UserAdminAction.RevokeAdmin && !current.IsTenantAdmin)
            throw new ForbiddenException("Only tenant administrators can change administrator rights.");
        string? result = null;
        switch (c.Action)
        {
            case UserAdminAction.Activate: await features.EnsureUserCapacityAsync(1, ct); await identity.SetActiveAsync(c.UserId, true, ct); break;
            case UserAdminAction.Deactivate: await identity.SetActiveAsync(c.UserId, false, ct); await identity.RevokeSessionsAsync(c.UserId, ct); break;
            case UserAdminAction.ResetPassword: result = await identity.ResetPasswordAsync(c.UserId, ct); break;
            case UserAdminAction.RevokeSessions: await identity.RevokeSessionsAsync(c.UserId, ct); break;
            case UserAdminAction.Unlock: await admin.UnlockAsync(c.UserId, ct); break;
            case UserAdminAction.ResetMfa: await admin.ResetMfaAsync(c.UserId, ct); break;
            case UserAdminAction.GrantAdmin: await identity.SetTenantAdminAsync(c.UserId, true, ct); break;
            case UserAdminAction.RevokeAdmin: await identity.SetTenantAdminAsync(c.UserId, false, ct); break;
        }
        await access.InvalidateAsync(tenant.RequireTenantId(), c.UserId, ct);
        return result;
    }
}

[RequirePermission(Permissions.Security.UsersManage)]
public sealed record DeleteUserCommand(Guid UserId) : ICommand;

internal sealed class DeleteUserHandler(IIdentityService identity, IUserDirectory directory, IRepository<Employee> employees, IRepository<UserGroup> groups, ICurrentUser current, IReadStore db)
    : IRequestHandler<DeleteUserCommand>
{
    public async Task Handle(DeleteUserCommand c, CancellationToken ct)
    {
        if (c.UserId == current.UserId) throw new DomainException("You cannot delete your own account.", "self_action");
        var u = await directory.GetAsync(c.UserId, ct) ?? throw new NotFoundException("User", c.UserId);
        if (u.EmployeeId is { } emp) (await employees.GetRequiredAsync(emp, ct)).LinkUser(null);
        var groupIds = await db.Query<UserGroupMember>().Where(m => m.UserId == c.UserId).Select(m => m.UserGroupId).Distinct().ToListAsync(ct);
        foreach (var gid in groupIds)
            (await groups.FirstOrDefaultAsync(new AdHocSpecification<UserGroup>(g => g.Id == gid, false, nameof(UserGroup.Members)), ct))?.RemoveMember(c.UserId);
        await identity.DeleteUserAsync(c.UserId, ct);
    }
}

// ======================= Groups =======================

public sealed record UserGroupDto(Guid Id, string Code, LocalizedText Name, string? Description, DataScope DefaultScope, bool IsSystem, int MemberCount, int PermissionCount);
public sealed record UserGroupMemberDto(Guid UserId, string DisplayName, string Email, DataScope Scope, string? ScopeValue);
public sealed record UserGroupDetailDto(Guid Id, string Code, LocalizedText Name, string? Description, DataScope DefaultScope, bool IsSystem, IReadOnlyList<string> Permissions,
    IReadOnlyList<string> UnmaskedFields, IReadOnlyList<UserGroupMemberDto> Members);
public sealed record PermissionCatalogEntry(string Module, string Entity, IReadOnlyList<PermissionInfo> Actions);

[RequirePermission(Permissions.Security.GroupsManage, Permissions.Security.UsersView)]
public sealed record ListUserGroupsQuery : IQuery<IReadOnlyList<UserGroupDto>>;

internal sealed class ListUserGroupsHandler(IReadStore db) : IRequestHandler<ListUserGroupsQuery, IReadOnlyList<UserGroupDto>>
{
    public async Task<IReadOnlyList<UserGroupDto>> Handle(ListUserGroupsQuery q, CancellationToken ct) =>
        (await db.Query<UserGroup>().Select(g => new { g, Members = g.Members.Count, Perms = g.Permissions.Count }).ToListAsync(ct))
        .OrderBy(x => x.g.Code)
        .Select(x => new UserGroupDto(x.g.Id, x.g.Code, x.g.Name, x.g.Description, x.g.DefaultScope, x.g.IsSystem, x.Members, x.Perms)).ToList();
}

[RequirePermission(Permissions.Security.GroupsManage)]
public sealed record GetUserGroupQuery(Guid Id) : IQuery<UserGroupDetailDto>;

internal sealed class GetUserGroupHandler(IReadStore db, IUserDirectory directory) : IRequestHandler<GetUserGroupQuery, UserGroupDetailDto>
{
    public async Task<UserGroupDetailDto> Handle(GetUserGroupQuery q, CancellationToken ct)
    {
        var g = await db.Query<UserGroup>().Include(x => x.Permissions).Include(x => x.Members).FirstOrDefaultAsync(x => x.Id == q.Id, ct) ?? throw new NotFoundException("UserGroup", q.Id);
        var users = (await directory.GetManyAsync(g.Members.Select(m => m.UserId), ct)).ToDictionary(u => u.UserId);
        return new UserGroupDetailDto(g.Id, g.Code, g.Name, g.Description, g.DefaultScope, g.IsSystem, g.Permissions.Select(p => p.PermissionCode).OrderBy(p => p).ToList(), g.UnmaskedFields,
            g.Members.Select(m => users.TryGetValue(m.UserId, out var u)
                ? new UserGroupMemberDto(m.UserId, u.DisplayName, u.Email, m.DataScope, m.ScopeValue)
                : new UserGroupMemberDto(m.UserId, "(deleted user)", "", m.DataScope, m.ScopeValue)).OrderBy(m => m.DisplayName).ToList());
    }
}

[RequirePermission(Permissions.Security.GroupsManage)]
public sealed record GetPermissionCatalogQuery : IQuery<IReadOnlyList<PermissionCatalogEntry>>;

internal sealed class GetPermissionCatalogHandler : IRequestHandler<GetPermissionCatalogQuery, IReadOnlyList<PermissionCatalogEntry>>
{
    public Task<IReadOnlyList<PermissionCatalogEntry>> Handle(GetPermissionCatalogQuery q, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PermissionCatalogEntry>>(Permissions.All.Where(p => !Permissions.IsPlatformPermission(p.Code))
            .GroupBy(p => (p.Module, p.Entity)).OrderBy(g => g.Key.Module).ThenBy(g => g.Key.Entity)
            .Select(g => new PermissionCatalogEntry(g.Key.Module, g.Key.Entity, g.OrderBy(p => p.Action).ToList())).ToList());
}

[RequirePermission(HCM.Domain.Security.Permissions.Security.GroupsManage)]
public sealed record SaveUserGroupCommand(Guid? Id, string Code, LocalizedText Name, string? Description, DataScope DefaultScope, IReadOnlyList<string> Permissions,
    IReadOnlyList<string> UnmaskedFields) : ICommand<Guid>;

public sealed class SaveUserGroupValidator : AbstractValidator<SaveUserGroupCommand>
{
    public SaveUserGroupValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50).Matches("^[A-Za-z0-9_\\-]+$");
        RuleFor(x => x.Name).Must(n => n.Values.Any(v => !string.IsNullOrWhiteSpace(v))).WithMessage("Name is required.");
        RuleForEach(x => x.UnmaskedFields).Must(f => MaskedFields.All.Contains(f)).WithMessage("Unknown sensitive field.");
    }
}

internal sealed class SaveUserGroupHandler(IRepository<UserGroup> repo, IReadStore db, ITenantContext tenant, IAccessService access, ICacheService cache)
    : IRequestHandler<SaveUserGroupCommand, Guid>
{
    public async Task<Guid> Handle(SaveUserGroupCommand c, CancellationToken ct)
    {
        var tenantId = tenant.RequireTenantId();
        UserGroup g;
        if (c.Id is null)
        {
            if (await db.Query<UserGroup>().AnyAsync(x => x.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Group {c.Code} already exists.");
            g = UserGroup.Create(tenantId, c.Code, c.Name, c.DefaultScope, c.Description);
            await repo.AddAsync(g, ct);
        }
        else
        {
            g = await repo.FirstOrDefaultAsync(new AdHocSpecification<UserGroup>(x => x.Id == c.Id, false, nameof(UserGroup.Permissions)), ct) ?? throw new NotFoundException("UserGroup", c.Id);
            if (g.Code == "ADMIN" && !c.Permissions.Contains(Permissions.Security.GroupsManage))
                throw new DomainException("The administrators group must keep group management rights.", "admin_lockout");
        }
        g.Update(c.Name, c.Description, c.DefaultScope, c.UnmaskedFields);
        g.SetPermissions(c.Permissions);
        await cache.RemoveByPrefixAsync($"t:{tenantId}:access:", ct);
        return g.Id;
    }
}

[RequirePermission(Permissions.Security.GroupsManage)]
public sealed record DeleteUserGroupCommand(Guid Id) : ICommand;

internal sealed class DeleteUserGroupHandler(IRepository<UserGroup> repo, ICacheService cache, ITenantContext tenant) : IRequestHandler<DeleteUserGroupCommand>
{
    public async Task Handle(DeleteUserGroupCommand c, CancellationToken ct)
    {
        var g = await repo.GetRequiredAsync(c.Id, ct);
        if (g.IsSystem) throw new ForbiddenException("System groups cannot be deleted.");
        repo.Remove(g);
        await cache.RemoveByPrefixAsync($"t:{tenant.RequireTenantId()}:access:", ct);
    }
}

public sealed record GroupMemberInput(Guid UserId, DataScope? Scope, string? ScopeValue);

/// <summary>Checks a membership scope: the values exist, and users without an employee record get a scope that does not depend on one.</summary>
internal static class ScopeValueRules
{
    public static async Task ValidateAsync(IReadStore db, DataScope scope, string? value, bool hasEmployee, CancellationToken ct)
    {
        var values = UserGroupMember.Split(value);
        if (!hasEmployee && scope is DataScope.Own or DataScope.Team or DataScope.TeamAllLevels)
            throw new DomainException($"This user has no employee record, so the {scope} scope would give them nothing. Choose All, or a scope with explicit values.", "scope_needs_employee");
        if (values.Count == 0)
        {
            if (scope == DataScope.Region) throw new DomainException("Choose at least one region.", "scope_value");
            if (!hasEmployee && scope is DataScope.Department or DataScope.LegalEntity or DataScope.Country or DataScope.Dimension)
                throw new DomainException($"This user has no employee record: choose the {scope} values explicitly (empty means the member's own).", "scope_needs_employee");
            return;
        }
        var ids = values.Select(v => Guid.TryParse(v, out var id) ? id : (Guid?)null).ToList();
        int found = scope switch
        {
            DataScope.Department when ids.All(i => i is not null) => await db.Query<Domain.Organization.Department>().CountAsync(d => ids.Contains(d.Id), ct),
            DataScope.LegalEntity when ids.All(i => i is not null) => await db.Query<Domain.Organization.LegalEntity>().CountAsync(l => ids.Contains(l.Id), ct),
            DataScope.Dimension when ids.All(i => i is not null) => await db.Query<Domain.Organization.DimensionValue>().CountAsync(v => ids.Contains(v.Id), ct),
            DataScope.Region => await RegionCountAsync(),
            DataScope.Country => values.All(v => v.Length == 2) ? values.Count : -1,
            DataScope.All or DataScope.Own or DataScope.Team or DataScope.TeamAllLevels => values.Count,
            _ => -1
        };
        if (found != values.Count) throw new DomainException($"Some {scope} scope values are not valid: {value}.", "scope_value");

        async Task<int> RegionCountAsync()
        {
            var codes = values.Select(v => v.ToUpperInvariant()).ToList();
            return await db.Query<Domain.Organization.Region>().CountAsync(r => ids.Contains(r.Id) || codes.Contains(r.Code), ct);
        }
    }
}

[RequirePermission(Permissions.Security.GroupsManage)]
public sealed record SetGroupMembersCommand(Guid GroupId, IReadOnlyList<GroupMemberInput> Add, IReadOnlyList<Guid> Remove) : ICommand;

internal sealed class SetGroupMembersHandler(IRepository<UserGroup> repo, IUserDirectory directory, IAccessService access, ITenantContext tenant, ICurrentUser current, IReadStore db)
    : IRequestHandler<SetGroupMembersCommand>
{
    public async Task Handle(SetGroupMembersCommand c, CancellationToken ct)
    {
        var g = await repo.FirstOrDefaultAsync(new AdHocSpecification<UserGroup>(x => x.Id == c.GroupId, false, nameof(UserGroup.Members)), ct) ?? throw new NotFoundException("UserGroup", c.GroupId);
        var known = (await directory.GetManyAsync(c.Add.Select(a => a.UserId), ct)).ToDictionary(u => u.UserId);
        foreach (var a in c.Add)
        {
            if (!known.TryGetValue(a.UserId, out var member)) throw new NotFoundException("User", a.UserId);
            var scope = a.Scope ?? g.DefaultScope;
            await ScopeValueRules.ValidateAsync(db, scope, a.ScopeValue, member.EmployeeId is not null, ct);
            g.AddMember(a.UserId, scope, a.ScopeValue);
        }
        if (g.Code == "ADMIN" && current.UserId is { } me && c.Remove.Contains(me)) throw new DomainException("You cannot remove yourself from the administrators group.", "admin_lockout");
        foreach (var r in c.Remove) g.RemoveMember(r);
        var tenantId = tenant.RequireTenantId();
        foreach (var uid in c.Add.Select(a => a.UserId).Concat(c.Remove).Distinct()) await access.InvalidateAsync(tenantId, uid, ct);
    }
}

// ======================= API keys =======================

public sealed record ApiKeyDto(Guid Id, string Name, string Prefix, IReadOnlyList<string> Scopes, DateTime? ExpiresAt, DateTime? LastUsedAt, bool IsRevoked, DateTime CreatedAt);
public sealed record CreatedApiKey(Guid Id, string Key);

[RequirePermission(Permissions.Security.ApiKeysManage), RequireModule(Modules.Api)]
public sealed record ListApiKeysQuery : IQuery<IReadOnlyList<ApiKeyDto>>;

internal sealed class ListApiKeysHandler(IReadStore db) : IRequestHandler<ListApiKeysQuery, IReadOnlyList<ApiKeyDto>>
{
    public async Task<IReadOnlyList<ApiKeyDto>> Handle(ListApiKeysQuery q, CancellationToken ct) =>
        (await db.Query<ApiKey>().OrderByDescending(k => k.CreatedAt).ToListAsync(ct))
        .Select(k => new ApiKeyDto(k.Id, k.Name, k.Prefix, k.Scopes, k.ExpiresAt, k.LastUsedAt, k.IsRevoked, k.CreatedAt)).ToList();
}

/// <summary>Creates an API key. The plain key is returned once; only a SHA-256 hash is stored.</summary>
[RequirePermission(Permissions.Security.ApiKeysManage), RequireModule(Modules.Api)]
public sealed record CreateApiKeyCommand(string Name, IReadOnlyList<string> Scopes, DateTime? ExpiresAt) : ICommand<CreatedApiKey>;

public sealed class CreateApiKeyValidator : AbstractValidator<CreateApiKeyCommand>
{
    public CreateApiKeyValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Scopes).NotEmpty();
        RuleForEach(x => x.Scopes).Must(s => Permissions.Exists(s) && !Permissions.IsPlatformPermission(s)).WithMessage("Unknown scope.");
        RuleFor(x => x.ExpiresAt).GreaterThan(DateTime.UtcNow).When(x => x.ExpiresAt is not null);
    }
}

internal sealed class CreateApiKeyHandler(IRepository<ApiKey> repo, ITenantContext tenant) : IRequestHandler<CreateApiKeyCommand, CreatedApiKey>
{
    public async Task<CreatedApiKey> Handle(CreateApiKeyCommand c, CancellationToken ct)
    {
        var prefix = "hcm_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var key = $"{prefix}.{secret}";
        var entity = ApiKey.Create(tenant.RequireTenantId(), c.Name, prefix, HashKey(key), c.Scopes, c.ExpiresAt);
        await repo.AddAsync(entity, ct);
        return new CreatedApiKey(entity.Id, key);
    }

    public static string HashKey(string key) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)));
}

[RequirePermission(Permissions.Security.ApiKeysManage), RequireModule(Modules.Api)]
public sealed record RevokeApiKeyCommand(Guid Id) : ICommand;

internal sealed class RevokeApiKeyHandler(IRepository<ApiKey> repo, ICacheService cache) : IRequestHandler<RevokeApiKeyCommand>
{
    public async Task Handle(RevokeApiKeyCommand c, CancellationToken ct)
    {
        var key = await repo.GetRequiredAsync(c.Id, ct);
        key.Revoke();
        await cache.RemoveAsync($"apikey:{key.Prefix}", ct);
    }
}

// ======================= Login history =======================

public sealed record LoginHistoryDto(Guid Id, Guid? UserId, string UserName, DateTime At, string? IpAddress, string? UserAgent, bool Succeeded, string? FailureReason, string Method);

[RequirePermission(Permissions.Security.AuditView)]
public sealed record ListLoginHistoryQuery(Guid? UserId, bool? Succeeded, DateTime? From, DateTime? To, int Page = 1, int PageSize = 50) : IQuery<PagedResult<LoginHistoryDto>>;

internal sealed class ListLoginHistoryHandler(IReadStore db, ITenantContext tenant) : IRequestHandler<ListLoginHistoryQuery, PagedResult<LoginHistoryDto>>
{
    public async Task<PagedResult<LoginHistoryDto>> Handle(ListLoginHistoryQuery q, CancellationToken ct)
    {
        var tenantId = tenant.RequireTenantId();
        var rows = db.Query<LoginHistory>().Where(l => l.TenantId == tenantId);
        if (q.UserId is not null) rows = rows.Where(l => l.UserId == q.UserId);
        if (q.Succeeded is not null) rows = rows.Where(l => l.Succeeded == q.Succeeded);
        if (q.From is not null) rows = rows.Where(l => l.At >= q.From);
        if (q.To is not null) rows = rows.Where(l => l.At <= q.To);
        var page = new PageRequest(q.Page, q.PageSize);
        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(l => l.At).Skip(page.Skip).Take(page.SafePageSize)
            .Select(l => new LoginHistoryDto(l.Id, l.UserId, l.UserName, l.At, l.IpAddress, l.UserAgent, l.Succeeded, l.FailureReason, l.Method)).ToListAsync(ct);
        return new PagedResult<LoginHistoryDto>(items, total, page.SafePage, page.SafePageSize);
    }
}

[Authenticated]
public sealed record GetMyLoginHistoryQuery : IQuery<IReadOnlyList<LoginHistoryDto>>;

internal sealed class GetMyLoginHistoryHandler(IReadStore db, ICurrentUser user) : IRequestHandler<GetMyLoginHistoryQuery, IReadOnlyList<LoginHistoryDto>>
{
    public async Task<IReadOnlyList<LoginHistoryDto>> Handle(GetMyLoginHistoryQuery q, CancellationToken ct)
    {
        var me = user.RequireUserId();
        return await db.Query<LoginHistory>().Where(l => l.UserId == me).OrderByDescending(l => l.At).Take(50)
            .Select(l => new LoginHistoryDto(l.Id, l.UserId, l.UserName, l.At, l.IpAddress, l.UserAgent, l.Succeeded, l.FailureReason, l.Method)).ToListAsync(ct);
    }
}
