using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Rules;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Attendance;
using HCM.Application.Features.Dashboards;
using HCM.Application.Features.Files;
using HCM.Application.Features.Integration;
using HCM.Application.Features.Jobs;
using HCM.Application.Features.Leave;
using HCM.Application.Features.Notifications;
using HCM.Application.Features.Organization;
using HCM.Application.Features.Payroll;
using HCM.Application.Features.Privacy;
using HCM.Application.Features.Reporting;
using HCM.Application.Features.Requests;
using HCM.Application.Features.Tenancy;
using HCM.Application.Features.Workflow;
using HCM.Domain.Common;
using Mapster;
using MapsterMapper;
using Microsoft.Extensions.DependencyInjection;

namespace HCM.Application;

public static class DependencyInjection
{
    /// <summary>Registers MediatR handlers and the request pipeline, validators, mapping and application services.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        var assembly = typeof(DependencyInjection).Assembly;

        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssembly(assembly);
            // Order matters: log everything, then establish tenant, authorise, check plan entitlement, validate, and finally run in a transaction.
            cfg.AddOpenBehavior(typeof(LoggingBehavior<,>));
            cfg.AddOpenBehavior(typeof(TenantBehavior<,>));
            cfg.AddOpenBehavior(typeof(AuthorizationBehavior<,>));
            cfg.AddOpenBehavior(typeof(EntityScopeBehavior<,>));
            cfg.AddOpenBehavior(typeof(FeatureGateBehavior<,>));
            cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
            cfg.AddOpenBehavior(typeof(TransactionBehavior<,>));
        });
        services.AddValidatorsFromAssembly(assembly, ServiceLifetime.Scoped, includeInternalTypes: true);

        var mapping = TypeAdapterConfig.GlobalSettings;
        mapping.Default.PreserveReference(true);
        mapping.Scan(assembly);
        services.AddSingleton(mapping);
        services.AddScoped<IMapper>(sp => new Mapper(sp.GetRequiredService<TypeAdapterConfig>()));

        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IExpressionEvaluator, ExpressionEvaluator>();

        // Security, entitlements and configuration
        services.AddScoped<IAccessService, AccessService>();
        services.AddScoped<IScopeResolver, ScopeResolver>();
        services.AddScoped<IFeatureGate, FeatureGate>();
        services.AddScoped<ISettingsResolver, SettingsResolver>();
        services.AddScoped(typeof(ISettingsProvider<>), typeof(SettingsProvider<>));

        // Domain services
        services.AddScoped<IWorkflowEngine, WorkflowEngine>();
        services.AddScoped<IApproverResolver, ApproverResolver>();
        services.AddScoped<IWorkCalendarService, WorkCalendarService>();
        services.AddScoped<ILeaveBalanceService, LeaveBalanceService>();
        services.AddScoped<IAttendanceCalculator, AttendanceCalculator>();
        services.AddScoped<IRosterPlanner, RosterPlanner>();
        services.AddScoped<IStaffingService, StaffingService>();
        services.AddScoped<RosterScope>();
        services.AddScoped<ShiftSwapService>();
        services.AddScoped<SwapNotifier>();
        services.AddScoped<IPayrollCalculator, PayrollCalculator>();
        services.AddScoped<Features.Payroll.YearEndBuilder>();
        services.AddScoped<Features.Payroll.ArrearsCalculator>();
        services.AddScoped<ICustomFieldValidator, CustomFieldValidator>();
        services.AddScoped<IReportEngine, ReportEngine>();
        services.AddScoped<IFileService, FileService>();
        services.AddScoped<LetterGenerator>();
        services.AddScoped<EmployeeEraser>();

        // Dashboards
        services.AddScoped<IPersonaResolver, PersonaResolver>();
        services.AddScoped<ScopedEmployees>();
        foreach (var metric in DashboardMetricCatalog.Types) services.AddScoped(typeof(IDashboardMetric), metric);

        // Background jobs (resolved by the job server per execution)
        services.AddScoped<RecurringJobs>();
        services.AddScoped<ReportExportRunner>();
        services.AddScoped<ReportSubscriptionRunner>();
        services.AddScoped<AnnouncementDispatcher>();
        services.AddScoped<WebhookDispatcher>();
        services.AddScoped<PersonalDataExporter>();
        services.AddScoped<DataRetentionJob>();
        services.AddScoped<BillingJob>();

        return services;
    }
}
