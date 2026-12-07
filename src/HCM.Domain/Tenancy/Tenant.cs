using HCM.Domain.Common;

namespace HCM.Domain.Tenancy;

public enum TenantStatus { Onboarding = 0, Trial = 1, Active = 2, PastDue = 3, Suspended = 4, Cancelled = 5 }

public sealed record Branding(
    string? LogoUrl, string PrimaryColor, string AccentColor, string SidebarColor, string? LoginBackgroundUrl,
    string? LoginTagline, string Theme)
{
    public static Branding Default => new(null, "#4F46E5", "#22D3EE", "#0F172A", null, null, "system");
}

/// <summary>A customer organization (the "Company" root of the org hierarchy).</summary>
public sealed class Tenant : Entity, IAggregateRoot
{
    private Tenant() { }

    public string Name { get; private set; } = default!;
    public string Subdomain { get; private set; } = default!;
    public TenantStatus Status { get; private set; }
    public string DefaultCulture { get; private set; } = "en";
    public string DefaultTimeZone { get; private set; } = "UTC";
    public string BaseCurrency { get; private set; } = "USD";
    public string? PrimaryCountryCode { get; private set; }
    public string? ContactEmail { get; private set; }
    public Branding Branding { get; private set; } = Branding.Default;
    /// <summary>Optional dedicated database (DB-per-tenant). Null = shared database.</summary>
    public string? ConnectionString { get; private set; }
    public int OnboardingStep { get; private set; }
    public DateTime? SuspendedAt { get; private set; }
    public string? SuspensionReason { get; private set; }
    public long StorageUsedBytes { get; private set; }

    public static Tenant Create(string name, string subdomain, string baseCurrency, string culture, string timeZone,
        string? countryCode, string? contactEmail)
    {
        var sub = Guard.NotEmpty(subdomain, nameof(subdomain), 63).ToLowerInvariant();
        Rule.Ensure(sub.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'),
            "invalid_subdomain", "Subdomain may only contain lowercase letters, digits and hyphens.");
        var tenant = new Tenant
        {
            Name = Guard.NotEmpty(name, nameof(name), 200),
            Subdomain = sub,
            BaseCurrency = baseCurrency.ToUpperInvariant(),
            DefaultCulture = culture,
            DefaultTimeZone = timeZone,
            PrimaryCountryCode = countryCode?.ToUpperInvariant(),
            ContactEmail = contactEmail,
            Status = TenantStatus.Onboarding
        };
        tenant.Raise(new TenantCreated(tenant.Id, tenant.Name));
        return tenant;
    }

    public void AdvanceOnboarding(int step)
    {
        if (step > OnboardingStep) OnboardingStep = step;
    }

    public void StartTrial() { Status = TenantStatus.Trial; }

    public void Activate()
    {
        Status = TenantStatus.Active;
        SuspendedAt = null;
        SuspensionReason = null;
    }

    public void MarkPastDue() { if (Status == TenantStatus.Active) Status = TenantStatus.PastDue; }

    public void Suspend(string reason, DateTime now)
    {
        Rule.Ensure(Status != TenantStatus.Cancelled, "tenant_cancelled", "Cancelled tenants cannot be suspended.");
        Status = TenantStatus.Suspended;
        SuspendedAt = now;
        SuspensionReason = Guard.NotEmpty(reason, nameof(reason));
        Raise(new TenantSuspended(Id, reason));
    }

    public void Cancel() { Status = TenantStatus.Cancelled; }

    public void UpdateProfile(string name, string culture, string timeZone, string? contactEmail)
    {
        Name = Guard.NotEmpty(name, nameof(name), 200);
        DefaultCulture = culture;
        DefaultTimeZone = timeZone;
        ContactEmail = contactEmail;
    }

    public void UpdateBranding(Branding branding) => Branding = branding;
    public void UseDedicatedDatabase(string? connectionString) => ConnectionString = connectionString;
    public void TrackStorage(long deltaBytes) => StorageUsedBytes = Math.Max(0, StorageUsedBytes + deltaBytes);

    public bool IsOperational => Status is TenantStatus.Trial or TenantStatus.Active or TenantStatus.PastDue or TenantStatus.Onboarding;
}

public sealed record TenantCreated(Guid TenantId, string Name) : DomainEvent, IIntegrationEvent;
public sealed record TenantSuspended(Guid TenantId, string Reason) : DomainEvent, IIntegrationEvent;
