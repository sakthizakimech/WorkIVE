using Hangfire;
using Hangfire.PostgreSql;
using Hangfire.SqlServer;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Application.Features.Integration;
using HCM.Application.Features.Jobs;
using HCM.Domain.Common;
using HCM.Infrastructure.Identity;
using HCM.Infrastructure.Integrations;
using HCM.Infrastructure.Messaging;
using HCM.Infrastructure.Persistence;
using HCM.Infrastructure.Seeding;
using HCM.Infrastructure.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace HCM.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var defaultConnection = configuration.GetConnectionString("Default") ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");
        var provider = DatabaseProviders.Resolve(configuration);

        // ---- Context ----
        services.AddHttpContextAccessor();
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<ICurrentUser, CurrentUser>();

        // ---- Persistence (dedicated-database tenants switch connection string per request) ----
        services.AddSingleton(new DatabaseOptions(provider));
        services.AddDbContext<HcmDbContext>((sp, options) =>
        {
            var tenant = sp.GetRequiredService<ITenantContext>();
            options.Use(provider, tenant.ConnectionString ?? defaultConnection);
            // Tracking stays the default so aggregates loaded through repositories persist their changes;
            // read handlers go through IReadStore, which applies AsNoTracking() explicitly.
            if (environment.IsDevelopment()) options.EnableSensitiveDataLogging().EnableDetailedErrors();
        });
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
        services.AddScoped<IReadStore, ReadStore>();
        services.AddScoped<IReportingConnection, ReportingConnection>();
        services.AddScoped<IDataRetentionStore, DataRetentionStore>();
        services.AddScoped<INumberSequenceService, NumberSequenceService>();
        services.AddScoped<IWorkflowSubjectStore, WorkflowSubjectStore>();
        services.AddScoped<OutboxProcessor>();

        // ---- Identity ----
        services.AddDataProtection().SetApplicationName("workive-hcm");
        services.AddIdentityCore<AppUser>(o =>
            {
                // Tenant password policy is enforced by the application (SecuritySettings); these are the platform floor.
                o.Password.RequiredLength = 8;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireDigit = false;
                o.User.RequireUniqueEmail = false; // same e-mail may exist in several tenants
                o.User.AllowedUserNameCharacters = "";
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = 1000; // lockout is applied per tenant policy by AuthService
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<HcmDbContext>()
            .AddDefaultTokenProviders();
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(1));
        services.AddOptions<JwtOptions>().Bind(configuration.GetSection("Jwt"))
            .Validate(o => !string.IsNullOrEmpty(o.SigningKey) && o.SigningKey.Length >= 32, "Jwt:SigningKey must be at least 32 characters.")
            .ValidateOnStart();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddScoped<IdentityService>();
        services.AddScoped<IIdentityService>(sp => sp.GetRequiredService<IdentityService>());
        services.AddScoped<IUserAdminService, UserAdminService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<SessionValidator>();

        // Statutory payroll rules per country (UAE: GPSSA/WPS/gratuity, India: PF/ESI/PT/TDS/gratuity).
        services.AddSingleton<HCM.Domain.Payroll.IPayrollCountryRule, HCM.Domain.Payroll.UaePayrollRule>();
        services.AddSingleton<HCM.Domain.Payroll.IPayrollCountryRule, HCM.Domain.Payroll.IndiaPayrollRule>();
        services.AddSingleton<HCM.Domain.Payroll.IPayrollCountryRule, HCM.Domain.Payroll.SaudiPayrollRule>();
        services.AddSingleton<HCM.Domain.Payroll.IPayrollCountryRule, HCM.Domain.Payroll.UkPayrollRule>();
        services.AddSingleton<HCM.Domain.Payroll.IPayrollCountryRule, HCM.Domain.Payroll.SingaporePayrollRule>();
        services.AddSingleton<HCM.Domain.Payroll.IPayrollCountryRule, HCM.Domain.Payroll.UsPayrollRule>();
        services.AddSingleton<HCM.Domain.Payroll.IPayrollCountryRuleRegistry, HCM.Domain.Payroll.PayrollCountryRuleRegistry>();

        // ---- Cache ----
        var redis = configuration["Redis:Configuration"];
        if (!string.IsNullOrWhiteSpace(redis))
        {
            var multiplexer = new Lazy<IConnectionMultiplexer>(() => ConnectionMultiplexer.Connect(redis));
            services.AddSingleton(_ => multiplexer.Value);
            services.AddStackExchangeRedisCache(o =>
            {
                o.InstanceName = configuration["Redis:InstanceName"] ?? "hcm:";
                o.ConnectionMultiplexerFactory = () => Task.FromResult(multiplexer.Value);
            });
            services.AddSingleton<ICacheService, RedisCacheService>();
            services.AddDataProtection().SetApplicationName("workive-hcm").PersistKeysToStackExchangeRedis(() => multiplexer.Value.GetDatabase(), "hcm:dataprotection-keys");
        }
        else
        {
            services.AddMemoryCache();
            services.AddSingleton<ICacheService, MemoryCacheService>();
        }

        // ---- Core services ----
        services.AddSingleton<IFieldEncryptor, AesFieldEncryptor>();
        services.AddSingleton<ITemplateRenderer, TemplateRenderer>();
        services.AddSingleton<IPdfGenerator, PdfGenerator>();
        services.AddSingleton<ISpreadsheetService, SpreadsheetService>();
        services.AddScoped<IExportService, ExportService>();
        if (string.Equals(configuration["Storage:Provider"], "S3", StringComparison.OrdinalIgnoreCase))
            services.AddHttpClient<IFileStorage, S3FileStorage>(c => c.Timeout = TimeSpan.FromMinutes(2));
        else
            services.AddSingleton<IFileStorage, LocalFileStorage>();

        // ---- Messaging ----
        services.Configure<SmtpOptions>(configuration.GetSection("Smtp"));
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddHttpClient<TwilioMessagingSender>(c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddTransient<ISmsSender>(sp => sp.GetRequiredService<TwilioMessagingSender>());
        services.AddTransient<IWhatsAppSender>(sp => sp.GetRequiredService<TwilioMessagingSender>());
        services.AddHttpClient<IPushSender, WebPushSender>(c => c.Timeout = TimeSpan.FromSeconds(15));
        // With Redis, SignalR uses it as a backplane so a notification reaches the user whichever instance they are connected to.
        var signalR = services.AddSignalR();
        if (!string.IsNullOrWhiteSpace(redis))
            signalR.AddStackExchangeRedis(redis, o => o.Configuration.ChannelPrefix = RedisChannel.Literal((configuration["Redis:InstanceName"] ?? "hcm:") + "signalr:"));
        services.AddSingleton<IRealtimeNotifier, SignalRNotifier>();
        services.AddScoped<INotificationService, NotificationService>();

        // ---- Integrations ----
        if (!string.IsNullOrWhiteSpace(configuration["Payments:Stripe:SecretKey"]))
        {
            services.AddSingleton<StripePaymentGateway>();
            services.AddSingleton<IPaymentGateway>(sp => sp.GetRequiredService<StripePaymentGateway>());
            services.AddSingleton<IPaymentWebhookParser>(sp => sp.GetRequiredService<StripePaymentGateway>());
        }
        else
        {
            // Outside development a real gateway is required unless a self-hosted demo opts in explicitly.
            if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing") && !configuration.GetValue<bool>("Payments:AllowDevelopmentGateway"))
                throw new InvalidOperationException("Payments:Stripe:SecretKey must be configured outside development (or set Payments:AllowDevelopmentGateway for a demo).");
            services.AddSingleton<DevelopmentPaymentGateway>();
            services.AddSingleton<IPaymentGateway>(sp => sp.GetRequiredService<DevelopmentPaymentGateway>());
            services.AddSingleton<IPaymentWebhookParser>(sp => sp.GetRequiredService<DevelopmentPaymentGateway>());
        }
        services.AddHttpClient<IRazorpayCheckout, RazorpayCheckout>(c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddHttpClient(WebhookSender.ClientName).ConfigurePrimaryHttpMessageHandler(() => WebhookSender.CreateHandler(configuration))
            .SetHandlerLifetime(TimeSpan.FromMinutes(5));
        services.AddSingleton<IWebhookSender, WebhookSender>();

        // ---- Background jobs ----
        var useSqlJobs = !string.Equals(configuration["Jobs:Storage"], "InMemory", StringComparison.OrdinalIgnoreCase);
        services.AddHangfire(cfg =>
        {
            cfg.SetDataCompatibilityLevel(CompatibilityLevel.Version_180).UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings();
            var jobsConnection = DatabaseProviders.NormalizeConnectionString(configuration.GetConnectionString("Jobs") ?? defaultConnection, provider);
            if (useSqlJobs && provider == DatabaseProvider.PostgreSql)
                cfg.UsePostgreSqlStorage(o => o.UseNpgsqlConnection(jobsConnection), new PostgreSqlStorageOptions
                {
                    SchemaName = "jobs", PrepareSchemaIfNecessary = true, QueuePollInterval = TimeSpan.FromSeconds(5),
                    InvisibilityTimeout = TimeSpan.FromMinutes(5)
                });
            else if (useSqlJobs)
                cfg.UseSqlServerStorage(jobsConnection, new SqlServerStorageOptions
                {
                    SchemaName = "jobs", PrepareSchemaIfNecessary = true, QueuePollInterval = TimeSpan.FromSeconds(5),
                    CommandBatchMaxTimeout = TimeSpan.FromMinutes(5), SlidingInvisibilityTimeout = TimeSpan.FromMinutes(5), UseRecommendedIsolationLevel = true
                });
            else
                cfg.UseInMemoryStorage();
        });
        if (configuration.GetValue("Jobs:RunServer", true))
            services.AddHangfireServer(o => { o.WorkerCount = configuration.GetValue("Jobs:Workers", Math.Max(2, Environment.ProcessorCount)); o.Queues = ["default"]; });
        services.AddSingleton<IBackgroundJobs, HangfireBackgroundJobs>();

        // ---- Provisioning & seeding ----
        services.AddScoped<TenantProvisioner>();
        services.AddScoped<ITenantProvisioner>(sp => sp.GetRequiredService<TenantProvisioner>());
        services.AddScoped<PlatformSeeder>();
        services.AddScoped<DemoDataSeeder>();
        services.AddScoped<MncDemoSeeder>();
        services.AddScoped<PlatformAdminSeeder>();
        services.AddHostedService<InfrastructureInitializer>();
        return services;
    }
}

/// <summary>On start-up: applies migrations (Database:AutoMigrate), seeds reference data, optionally the demo tenant, and registers recurring jobs.</summary>
public sealed class InfrastructureInitializer(IServiceProvider services, IConfiguration configuration, ILogger<InfrastructureInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        if (configuration.GetValue("Database:AutoMigrate", false))
        {
            logger.LogInformation("Applying database migrations");
            await sp.GetRequiredService<HcmDbContext>().Database.MigrateAsync(ct);
        }
        if (configuration.GetValue("Seed:Platform", true)) await sp.GetRequiredService<PlatformSeeder>().SeedAsync(ct);
        await sp.GetRequiredService<PlatformAdminSeeder>().SeedAsync(ct);
        await UpgradeTenantsAsync(sp, ct);
        if (configuration.GetValue("Seed:Demo", false))
        {
            await sp.GetRequiredService<DemoDataSeeder>().SeedAsync(ct);
            await sp.GetRequiredService<MncDemoSeeder>().SeedAsync(ct);
        }
        try { await sp.GetRequiredService<MncDemoSeeder>().BackfillAsync(ct); }
        catch (Exception ex) { logger.LogError(ex, "Updating the demo tenant failed"); }
        if (configuration.GetValue("Jobs:RegisterRecurring", true))
        {
            var jobs = sp.GetRequiredService<IBackgroundJobs>();
            RecurringJobs.Register(jobs);
            jobs.Recurring<OutboxProcessor>("outbox", p => p.ProcessAsync(CancellationToken.None), "* * * * *");
        }
    }

    private async Task UpgradeTenantsAsync(IServiceProvider sp, CancellationToken ct)
    {
        var db = sp.GetRequiredService<HcmDbContext>();
        var tenantIds = await db.Set<HCM.Domain.Tenancy.Tenant>().IgnoreQueryFilters().Where(t => !t.IsDeleted).Select(t => t.Id).ToListAsync(ct);
        var provisioner = sp.GetRequiredService<ITenantProvisioner>();
        foreach (var id in tenantIds)
        {
            try { await provisioner.UpgradeAsync(id, ct); }
            catch (Exception ex) { logger.LogError(ex, "Upgrading tenant {TenantId} failed", id); }
        }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
