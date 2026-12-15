using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Security;
using HCM.Application.Features.Attendance;
using HCM.Application.Features.Platform;
using HCM.Domain.Common;
using MediatR;
using NSubstitute;

namespace HCM.Application.Tests;

public class PipelineBehaviorTests
{
    private static readonly RequestHandlerDelegate<IReadOnlyList<TeamTimesheetDto>> Ok = _ => Task.FromResult<IReadOnlyList<TeamTimesheetDto>>([]);

    [Fact]
    public async Task Tenant_scoped_requests_fail_without_a_tenant()
    {
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns((Guid?)null);
        var behavior = new TenantBehavior<ListTeamTimesheetsQuery, IReadOnlyList<TeamTimesheetDto>>(tenant);
        var ex = await Assert.ThrowsAnyAsync<DomainException>(() => behavior.Handle(new ListTeamTimesheetsQuery(), Ok, default));
        Assert.Equal("tenant_required", ex.Code);
    }

    [Fact]
    public async Task Missing_permission_is_forbidden()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAuthenticated.Returns(true);
        var access = Substitute.For<IAccessService>();
        access.HasPermissionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(false);
        var behavior = new AuthorizationBehavior<ListTeamTimesheetsQuery, IReadOnlyList<TeamTimesheetDto>>(user, access);
        await Assert.ThrowsAsync<ForbiddenException>(() => behavior.Handle(new ListTeamTimesheetsQuery(), Ok, default));
    }

    [Fact]
    public async Task Granted_permission_passes_through()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAuthenticated.Returns(true);
        var access = Substitute.For<IAccessService>();
        access.HasPermissionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        var behavior = new AuthorizationBehavior<ListTeamTimesheetsQuery, IReadOnlyList<TeamTimesheetDto>>(user, access);
        Assert.Empty(await behavior.Handle(new ListTeamTimesheetsQuery(), Ok, default));
    }

    [Fact]
    public async Task Anonymous_callers_must_authenticate()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAuthenticated.Returns(false);
        var behavior = new AuthorizationBehavior<ListTeamTimesheetsQuery, IReadOnlyList<TeamTimesheetDto>>(user, Substitute.For<IAccessService>());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => behavior.Handle(new ListTeamTimesheetsQuery(), Ok, default));
    }

    [Fact]
    public async Task Platform_requests_need_a_platform_administrator()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAuthenticated.Returns(true);
        user.IsPlatformAdmin.Returns(false);
        var behavior = new AuthorizationBehavior<GetPlatformMetricsQuery, PlatformMetricsDto>(user, Substitute.For<IAccessService>());
        await Assert.ThrowsAsync<ForbiddenException>(() => behavior.Handle(new GetPlatformMetricsQuery(), _ => Task.FromResult<PlatformMetricsDto>(null!), default));
    }

    [Fact]
    public async Task Modules_outside_the_plan_are_blocked()
    {
        var gate = Substitute.For<IFeatureGate>();
        gate.IsModuleEnabledAsync("Attendance", Arg.Any<CancellationToken>()).Returns(false);
        var behavior = new FeatureGateBehavior<ListTeamTimesheetsQuery, IReadOnlyList<TeamTimesheetDto>>(gate);
        await Assert.ThrowsAsync<ForbiddenException>(() => behavior.Handle(new ListTeamTimesheetsQuery(), Ok, default));
    }
}
