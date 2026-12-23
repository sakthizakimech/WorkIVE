using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HCM.Application.Features.Tenancy;

// ======================= Sign-up & onboarding =======================

public sealed record PublicPlanDto(Guid Id, string Code, string Name, PlanTier Tier, string? Description, int MaxEmployees, int MaxUsers, int StorageGb, int TrialDays,
    IReadOnlyList<string> Modules, IReadOnlyList<string> Features, IReadOnlyList<PlanPriceDto> Prices);
public sealed record PlanPriceDto(string Currency, decimal MonthlyPerEmployee, decimal AnnualPerEmployee);

[AllowWithoutTenant, AllowAnonymousRequest]
public sealed record ListPublicPlansQuery : IQuery<IReadOnlyList<PublicPlanDto>>;

internal sealed class ListPublicPlansHandler(IReadStore db) : IRequestHandler<ListPublicPlansQuery, IReadOnlyList<PublicPlanDto>>
{
    public async Task<IReadOnlyList<PublicPlanDto>> Handle(ListPublicPlansQuery q, CancellationToken ct)
    {
        var plans = await db.Query<Plan>().Include(p => p.Prices).Where(p => p.IsActive && p.IsPublic).OrderBy(p => p.SortOrder).ToListAsync(ct);
        return plans.Select(PlanMapping.ToDto).ToList();
    }
}

internal static class PlanMapping
{
    public static PublicPlanDto ToDto(Plan p) => new(p.Id, p.Code, p.Name, p.Tier, p.Description, p.MaxEmployees, p.MaxUsers, p.StorageGb, p.TrialDays, p.Modules, p.Features,
        p.Prices.Select(x => new PlanPriceDto(x.Currency, x.MonthlyPerEmployee, x.AnnualPerEmployee)).ToList());
}

public static class ReservedSubdomains
{
    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
    {
        "www", "app", "api", "admin", "platform", "mail", "smtp", "status", "docs", "help", "support", "billing", "auth", "login", "static", "cdn", "assets", "hangfire", "dev", "staging", "test"
    };
}

[AllowWithoutTenant, AllowAnonymousRequest]
public sealed record CheckSubdomainQuery(string Subdomain) : IQuery<bool>;

internal sealed class CheckSubdomainHandler(IReadStore db) : IRequestHandler<CheckSubdomainQuery, bool>
{
    public async Task<bool> Handle(CheckSubdomainQuery q, CancellationToken ct)
    {
        var s = q.Subdomain.Trim().ToLowerInvariant();
        if (s.Length < 3 || s.Length > 63 || ReservedSubdomains.All.Contains(s) || !s.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-') || s.StartsWith('-') || s.EndsWith('-'))
            return false;
        return !await db.Query<Tenant>().AnyAsync(t => t.Subdomain == s, ct);
    }
}

public sealed record SignUpResult(Guid TenantId, string Subdomain, Guid AdminUserId, DateTime? TrialEndsAt);

[AllowWithoutTenant, AllowAnonymousRequest]
public sealed record SignUpTenantCommand(string CompanyName, string Subdomain, string CountryCode, string BaseCurrency, string Culture, string TimeZone,
    string AdminName, string AdminEmail, string AdminPassword, string? AdminPhone, string PlanCode, int EstimatedEmployees, bool AcceptTerms) : ICommand<SignUpResult>;

public sealed class SignUpTenantValidator : AbstractValidator<SignUpTenantCommand>
{
    public SignUpTenantValidator()
    {
        RuleFor(x => x.CompanyName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Subdomain).NotEmpty().Length(3, 63).Matches("^[a-z0-9]([a-z0-9-]*[a-z0-9])?$").WithMessage("Use lowercase letters, digits and hyphens.")
            .Must(s => !ReservedSubdomains.All.Contains(s)).WithMessage("This subdomain is reserved.");
        RuleFor(x => x.CountryCode).NotEmpty().Length(2);
        RuleFor(x => x.BaseCurrency).NotEmpty().Length(3);
        RuleFor(x => x.Culture).Must(c => c is "en" or "ar").WithMessage("Supported languages: en, ar.");
        RuleFor(x => x.TimeZone).NotEmpty().Must(BeTimeZone).WithMessage("Unknown time zone.");
        RuleFor(x => x.AdminName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.AdminEmail).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.AdminPassword).NotEmpty().MinimumLength(10).Matches("[A-Z]").Matches("[a-z]").Matches("[0-9]")
            .WithMessage("Password must be at least 10 characters with upper, lower case letters and a digit.");
        RuleFor(x => x.PlanCode).NotEmpty();
        RuleFor(x => x.EstimatedEmployees).InclusiveBetween(1, 100_000);
        RuleFor(x => x.AcceptTerms).Equal(true).WithMessage("You must accept the terms of service.");
    }

    private static bool BeTimeZone(string tz)
    {
        try { TimeZoneInfo.FindSystemTimeZoneById(tz); return true; } catch (TimeZoneNotFoundException) { return false; } catch (InvalidTimeZoneException) { return false; }
    }
}

internal sealed class SignUpTenantHandler(IRepository<Tenant> tenants, IRepository<Subscription> subscriptions, IReadStore db, ITenantContext tenantContext,
    IIdentityService identity, ITenantProvisioner provisioner, IUnitOfWork uow, IClock clock) : IRequestHandler<SignUpTenantCommand, SignUpResult>
{
    public async Task<SignUpResult> Handle(SignUpTenantCommand c, CancellationToken ct)
    {
        var subdomain = c.Subdomain.Trim().ToLowerInvariant();
        if (await db.Query<Tenant>().AnyAsync(t => t.Subdomain == subdomain, ct)) throw new ConflictException("This subdomain is already taken.");
        var plan = await db.Query<Plan>().Include(p => p.Prices).FirstOrDefaultAsync(p => p.Code == c.PlanCode.ToLower() && p.IsActive && p.IsPublic, ct)
            ?? throw new NotFoundException("Plan", c.PlanCode);
        if (!plan.IsUnlimitedEmployees && c.EstimatedEmployees > plan.MaxEmployees)
            throw new DomainException($"The {plan.Name} plan supports up to {plan.MaxEmployees} employees.", "plan_limit");
        var currency = plan.Prices.Any(p => p.Currency.Equals(c.BaseCurrency, StringComparison.OrdinalIgnoreCase)) ? c.BaseCurrency : plan.Prices.First().Currency;

        var tenant = Tenant.Create(c.CompanyName.Trim(), subdomain, c.BaseCurrency, c.Culture, c.TimeZone, c.CountryCode, c.AdminEmail.Trim());
        await tenants.AddAsync(tenant, ct);
        var now = clock.UtcNow;
        var sub = Subscription.StartTrial(tenant.Id, plan, currency, c.EstimatedEmployees, now);
        await subscriptions.AddAsync(sub, ct);
        await uow.SaveChangesAsync(ct);

        Guid adminUserId;
        using (tenantContext.BeginScope(tenant.Id, plan.Code))
        {
            await provisioner.ProvisionAsync(tenant.Id, c.CountryCode.ToUpperInvariant(), c.BaseCurrency.ToUpperInvariant(), ct);
            var created = await identity.CreateUserAsync(tenant.Id, c.AdminEmail.Trim(), c.AdminName.Trim(), null, c.Culture, c.AdminPhone, true, c.AdminPassword, ct);
            adminUserId = created.UserId;
            tenant.AdvanceOnboarding(1);
            await uow.SaveChangesAsync(ct);
        }
        return new SignUpResult(tenant.Id, tenant.Subdomain, adminUserId, sub.TrialEndsAt);
    }
}

public sealed record OnboardingStatusDto(int CurrentStep, bool IsComplete, IReadOnlyList<OnboardingStepDto> Steps);
public sealed record OnboardingStepDto(int Number, string Key, bool Done);

public static class OnboardingSteps
{
    public static readonly string[] Keys = ["account", "company", "legal_entities", "organization", "employees", "users", "done"];
    public static int Final => Keys.Length - 1;
}

[RequirePermission(Permissions.Tenant.Manage)]
public sealed record GetOnboardingStatusQuery : IQuery<OnboardingStatusDto>;

internal sealed class GetOnboardingStatusHandler(IReadStore db, ITenantContext tenant) : IRequestHandler<GetOnboardingStatusQuery, OnboardingStatusDto>
{
    public async Task<OnboardingStatusDto> Handle(GetOnboardingStatusQuery q, CancellationToken ct)
    {
        var id = tenant.RequireTenantId();
        var t = await db.Query<Tenant>().FirstAsync(x => x.Id == id, ct);
        var steps = OnboardingSteps.Keys.Select((k, i) => new OnboardingStepDto(i, k, t.OnboardingStep >= i)).ToList();
        return new OnboardingStatusDto(t.OnboardingStep, t.Status != TenantStatus.Onboarding, steps);
    }
}

[RequirePermission(Permissions.Tenant.Manage)]
public sealed record CompleteOnboardingStepCommand(int Step) : ICommand<OnboardingStatusDto>;

internal sealed class CompleteOnboardingStepHandler(IRepository<Tenant> tenants, ITenantContext tenant, IReadStore db, ICacheService cache, ISender sender)
    : IRequestHandler<CompleteOnboardingStepCommand, OnboardingStatusDto>
{
    public async Task<OnboardingStatusDto> Handle(CompleteOnboardingStepCommand c, CancellationToken ct)
    {
        var t = await tenants.GetRequiredAsync(tenant.RequireTenantId(), ct);
        if (c.Step < 1 || c.Step > OnboardingSteps.Final) throw new DomainException("Unknown onboarding step.", "invalid_step");
        if (c.Step == OnboardingSteps.Final)
        {
            if (!await db.Query<Domain.Organization.LegalEntity>().AnyAsync(ct)) throw new DomainException("Create at least one legal entity before finishing.", "legal_entity_required");
            var sub = await db.Query<Subscription>().OrderByDescending(s => s.CreatedAt).FirstOrDefaultAsync(ct);
            if (t.Status == TenantStatus.Onboarding)
            {
                if (sub?.Status == SubscriptionStatus.Active) t.Activate(); else t.StartTrial();
            }
            await cache.RemoveAsync($"tenant:sub:{t.Subdomain}", ct);
            await cache.RemoveAsync($"tenant:id:{t.Id}", ct);
        }
        t.AdvanceOnboarding(c.Step);
        return await sender.Send(new GetOnboardingStatusQuery(), ct);
    }
}

public sealed record TenantProfileDto(Guid Id, string Name, string Subdomain, TenantStatus Status, string DefaultCulture, string DefaultTimeZone, string BaseCurrency,
    string? PrimaryCountryCode, string? ContactEmail, Branding Branding, long StorageUsedBytes);

[Authenticated]
public sealed record GetTenantProfileQuery : IQuery<TenantProfileDto>;

internal sealed class GetTenantProfileHandler(IReadStore db, ITenantContext tenant) : IRequestHandler<GetTenantProfileQuery, TenantProfileDto>
{
    public async Task<TenantProfileDto> Handle(GetTenantProfileQuery q, CancellationToken ct)
    {
        var id = tenant.RequireTenantId();
        var t = await db.Query<Tenant>().FirstAsync(x => x.Id == id, ct);
        return new TenantProfileDto(t.Id, t.Name, t.Subdomain, t.Status, t.DefaultCulture, t.DefaultTimeZone, t.BaseCurrency, t.PrimaryCountryCode, t.ContactEmail, t.Branding, t.StorageUsedBytes);
    }
}

[RequirePermission(Permissions.Tenant.Manage)]
public sealed record UpdateTenantProfileCommand(string Name, string DefaultCulture, string DefaultTimeZone, string? ContactEmail) : ICommand;

public sealed class UpdateTenantProfileValidator : AbstractValidator<UpdateTenantProfileCommand>
{
    public UpdateTenantProfileValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.DefaultCulture).Must(c => c is "en" or "ar");
        RuleFor(x => x.DefaultTimeZone).NotEmpty();
        RuleFor(x => x.ContactEmail).EmailAddress().When(x => !string.IsNullOrEmpty(x.ContactEmail));
    }
}

internal sealed class UpdateTenantProfileHandler(IRepository<Tenant> tenants, ITenantContext tenant, ICacheService cache) : IRequestHandler<UpdateTenantProfileCommand>
{
    public async Task Handle(UpdateTenantProfileCommand c, CancellationToken ct)
    {
        var t = await tenants.GetRequiredAsync(tenant.RequireTenantId(), ct);
        t.UpdateProfile(c.Name.Trim(), c.DefaultCulture, c.DefaultTimeZone, c.ContactEmail);
        await cache.RemoveAsync($"tenant:sub:{t.Subdomain}", ct);
        await cache.RemoveAsync($"tenant:id:{t.Id}", ct);
    }
}

// ======================= Subscription & billing =======================

public sealed record SubscriptionDto(Guid Id, string PlanCode, string PlanName, PlanTier Tier, SubscriptionStatus Status, BillingCycle BillingCycle, string Currency, int Seats,
    decimal UnitPrice, decimal RecurringAmount, DateTime? TrialEndsAt, DateTime CurrentPeriodStart, DateTime CurrentPeriodEnd, bool CancelAtPeriodEnd,
    int ActiveEmployees, int MaxEmployees, int ActiveUsers, int MaxUsers, long StorageUsedBytes, int StorageGb, IReadOnlyList<string> Modules);

public sealed record InvoiceDto(Guid Id, string Number, InvoiceStatus Status, string Currency, DateTime IssuedAt, DateTime DueAt, DateTime? PaidAt, decimal Subtotal,
    decimal TaxRate, decimal TaxAmount, decimal Total, IReadOnlyList<InvoiceLineDto> Lines, bool CanPayOnline = false);
public sealed record InvoiceLineDto(string Description, int Quantity, decimal UnitPrice, decimal Amount);

internal static class BillingRules
{
    /// <summary>Tax applied to subscription invoices by the tenant's country (UAE VAT, India GST).</summary>
    public static decimal TaxRateFor(string? country) => country?.ToUpperInvariant() switch
    {
        "AE" => 0.05m,
        "IN" => 0.18m,
        "SA" => 0.15m,
        "GB" => 0.20m,
        "SG" => 0.09m,
        _ => 0m
    };

    public const int GraceDaysBeforeSuspension = 14;

    public static async Task<string> NextInvoiceNumberAsync(IReadStore db, DateTime now, CancellationToken ct)
    {
        var prefix = $"INV-{now:yyyyMM}-";
        var count = await db.QueryAllTenants<Invoice>().CountAsync(i => i.Number.StartsWith(prefix), ct);
        return $"{prefix}{count + 1:00000}";
    }

    public static InvoiceDto ToDto(Invoice i) => new(i.Id, i.Number, i.Status, i.Currency, i.IssuedAt, i.DueAt, i.PaidAt, i.Subtotal, i.TaxRate, i.TaxAmount, i.Total,
        i.Lines.Select(l => new InvoiceLineDto(l.Description, l.Quantity, l.UnitPrice, l.Amount)).ToList());

    /// <summary>Drops an unpaid purchase and voids its invoice, which would otherwise be paid for nothing.</summary>
    public static async Task VoidPendingAsync(Subscription sub, IRepository<Invoice> invoices, CancellationToken ct)
    {
        if (sub.PendingInvoiceId is { } id && await invoices.FirstOrDefaultAsync(new AdHocSpecification<Invoice>(i => i.Id == id && i.Status == InvoiceStatus.Open), ct) is { } abandoned)
            abandoned.Void();
        sub.ClearPendingPurchase();
    }

    public static Task<int> ActiveEmployeesAsync(IReadStore db, CancellationToken ct) =>
        db.Query<Employee>().CountAsync(e => e.Status != EmploymentStatus.Terminated, ct);
}

[RequirePermission(Permissions.Tenant.Billing)]
public sealed record GetSubscriptionQuery : IQuery<SubscriptionDto?>;

internal sealed class GetSubscriptionHandler(IReadStore db, ITenantContext tenant, IUserDirectory users) : IRequestHandler<GetSubscriptionQuery, SubscriptionDto?>
{
    public async Task<SubscriptionDto?> Handle(GetSubscriptionQuery q, CancellationToken ct)
    {
        var id = tenant.RequireTenantId();
        var sub = await db.Query<Subscription>().OrderByDescending(s => s.CreatedAt).FirstOrDefaultAsync(ct);
        if (sub is null) return null;
        var plan = await db.Query<Plan>().FirstAsync(p => p.Id == sub.PlanId, ct);
        var t = await db.Query<Tenant>().FirstAsync(x => x.Id == id, ct);
        return new SubscriptionDto(sub.Id, plan.Code, plan.Name, plan.Tier, sub.Status, sub.BillingCycle, sub.Currency, sub.Seats, sub.UnitPrice, sub.RecurringAmount,
            sub.TrialEndsAt, sub.CurrentPeriodStart, sub.CurrentPeriodEnd, sub.CancelAtPeriodEnd, await BillingRules.ActiveEmployeesAsync(db, ct), plan.MaxEmployees,
            await users.CountActiveUsersAsync(ct), plan.MaxUsers, t.StorageUsedBytes, plan.StorageGb, plan.Modules);
    }
}

[RequirePermission(Permissions.Tenant.Billing)]
public sealed record ListInvoicesQuery : IQuery<IReadOnlyList<InvoiceDto>>;

internal sealed class ListInvoicesHandler(IReadStore db, IRazorpayCheckout razorpay) : IRequestHandler<ListInvoicesQuery, IReadOnlyList<InvoiceDto>>
{
    public async Task<IReadOnlyList<InvoiceDto>> Handle(ListInvoicesQuery q, CancellationToken ct) =>
        (await db.Query<Invoice>().Include(i => i.Lines).Where(i => i.Status != InvoiceStatus.Draft).OrderByDescending(i => i.IssuedAt).Take(120).ToListAsync(ct))
        .Select(i => BillingRules.ToDto(i) with { CanPayOnline = i.Status == InvoiceStatus.Open && i.Total > 0 && razorpay.Supports(i.Currency) }).ToList();
}

[RequirePermission(Permissions.Tenant.Billing)]
public sealed record GetInvoicePdfQuery(Guid InvoiceId) : IQuery<Common.Models.FileDto>;

internal sealed class GetInvoicePdfHandler(IReadStore db, ITenantContext tenant, IPdfGenerator pdf) : IRequestHandler<GetInvoicePdfQuery, Common.Models.FileDto>
{
    public async Task<Common.Models.FileDto> Handle(GetInvoicePdfQuery q, CancellationToken ct)
    {
        var inv = await db.Query<Invoice>().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == q.InvoiceId, ct) ?? throw new NotFoundException("Invoice", q.InvoiceId);
        var id = tenant.RequireTenantId();
        var t = await db.Query<Tenant>().FirstAsync(x => x.Id == id, ct);
        var rows = inv.Lines.Select(l => (IReadOnlyList<string>)[l.Description, l.Quantity.ToString(), l.UnitPrice.ToString("N2"), l.Amount.ToString("N2")]).ToList();
        rows.Add(["", "", "Subtotal", inv.Subtotal.ToString("N2")]);
        rows.Add(["", "", $"Tax ({inv.TaxRate:P0})", inv.TaxAmount.ToString("N2")]);
        rows.Add(["", "", $"Total ({inv.Currency})", inv.Total.ToString("N2")]);
        var bytes = pdf.RenderTable($"Invoice {inv.Number}", ["Description", "Qty", "Unit price", "Amount"], rows,
            $"{t.Name} · Issued {inv.IssuedAt:yyyy-MM-dd} · Due {inv.DueAt:yyyy-MM-dd} · {inv.Status}", t.Branding.PrimaryColor, "WorkIVE HCM", false);
        return new Common.Models.FileDto(bytes, "application/pdf", $"{inv.Number}.pdf");
    }
}

public sealed record CheckoutDto(Guid InvoiceId, string? CheckoutUrl, decimal Amount, string Currency, bool PaidImmediately);

/// <summary>Converts a trial (or expired) subscription to paid: issues the first invoice and returns a hosted checkout link.</summary>
[RequirePermission(Permissions.Tenant.Billing)]
public sealed record StartCheckoutCommand(string PlanCode, BillingCycle Cycle, int Seats, string SuccessUrl, string CancelUrl) : ICommand<CheckoutDto>;

public sealed class StartCheckoutValidator : AbstractValidator<StartCheckoutCommand>
{
    public StartCheckoutValidator()
    {
        RuleFor(x => x.Seats).InclusiveBetween(1, 100_000);
        RuleFor(x => x.SuccessUrl).Must(u => Uri.TryCreate(u, UriKind.Absolute, out var x) && (x.Scheme == Uri.UriSchemeHttps || x.IsLoopback)).WithMessage("Success URL must be https.");
        RuleFor(x => x.CancelUrl).Must(u => Uri.TryCreate(u, UriKind.Absolute, out var x) && (x.Scheme == Uri.UriSchemeHttps || x.IsLoopback)).WithMessage("Cancel URL must be https.");
    }
}

internal sealed class StartCheckoutHandler(IRepository<Subscription> subs, IRepository<Invoice> invoices, IReadStore db, ITenantContext tenant, IPaymentGateway payments,
    IRazorpayCheckout razorpay, IClock clock) : IRequestHandler<StartCheckoutCommand, CheckoutDto>
{
    public async Task<CheckoutDto> Handle(StartCheckoutCommand c, CancellationToken ct)
    {
        var tenantId = tenant.RequireTenantId();
        var t = await db.Query<Tenant>().FirstAsync(x => x.Id == tenantId, ct);
        var subId = await db.Query<Subscription>().OrderByDescending(s => s.CreatedAt).Select(s => s.Id).FirstOrDefaultAsync(ct);
        if (subId == Guid.Empty) throw new NotFoundException("Subscription", tenantId);
        var sub = await subs.GetRequiredAsync(subId, ct);
        if (sub.Status == SubscriptionStatus.Active) throw new ConflictException("The subscription is already active; use change plan instead.");
        var plan = await db.Query<Plan>().Include(p => p.Prices).FirstOrDefaultAsync(p => p.Code == c.PlanCode.ToLower() && p.IsActive, ct) ?? throw new NotFoundException("Plan", c.PlanCode);
        var employees = await BillingRules.ActiveEmployeesAsync(db, ct);
        var seats = Math.Max(c.Seats, employees);
        sub.UpdateSeats(seats, plan);
        var unit = plan.GetPrice(sub.Currency).PriceFor(c.Cycle);
        var now = clock.UtcNow;
        var inv = Invoice.Create(tenantId, sub.Id, await BillingRules.NextInvoiceNumberAsync(db, now, ct), sub.Currency, BillingRules.TaxRateFor(t.PrimaryCountryCode), now, 7);
        inv.AddLine($"{plan.Name} – {c.Cycle} ({seats} employees)", seats, unit);
        inv.Finalize();
        await invoices.AddAsync(inv, ct);
        if (razorpay.Supports(inv.Currency))
        {
            if (sub.Status == SubscriptionStatus.Active) throw new ConflictException("The subscription is already active; change the plan instead.");
            // The browser pays this invoice next (CreateRazorpayOrderCommand).
            await BillingRules.VoidPendingAsync(sub, invoices, ct);
            sub.SetPendingPurchase(plan, c.Cycle, inv.Id);
            return new CheckoutDto(inv.Id, null, inv.Total, inv.Currency, false);
        }
        var customer = await payments.EnsureCustomerAsync(tenantId, t.Name, t.ContactEmail, sub.ExternalCustomerId, ct);
        sub.LinkExternal(customer, sub.ExternalSubscriptionId);
        sub.SetPendingPurchase(plan, c.Cycle, inv.Id);
        var checkout = await payments.CreateCheckoutAsync(customer, inv.Total, inv.Currency, inv.Lines.First().Description, inv.Id.ToString(), c.SuccessUrl, c.CancelUrl, ct);
        return new CheckoutDto(inv.Id, checkout.Url, inv.Total, inv.Currency, false);
    }
}


public sealed record ChangePlanResultDto(string PlanCode, BillingCycle Cycle, decimal ProrationAmount, string Currency, Guid? InvoiceId, bool AwaitingPayment = false);

[RequirePermission(Permissions.Tenant.Billing)]
public sealed record ChangePlanCommand(string PlanCode, BillingCycle Cycle) : ICommand<ChangePlanResultDto>;

internal sealed class ChangePlanHandler(IRepository<Subscription> subs, IRepository<Invoice> invoices, IReadStore db, ITenantContext tenant, IUserDirectory users,
    IPaymentGateway payments, IRazorpayCheckout razorpay, ICacheService cache, IClock clock) : IRequestHandler<ChangePlanCommand, ChangePlanResultDto>
{
    public async Task<ChangePlanResultDto> Handle(ChangePlanCommand c, CancellationToken ct)
    {
        var tenantId = tenant.RequireTenantId();
        var t = await db.Query<Tenant>().FirstAsync(x => x.Id == tenantId, ct);
        var subId = await db.Query<Subscription>().Where(s => s.Status != SubscriptionStatus.Cancelled && s.Status != SubscriptionStatus.Expired)
            .OrderByDescending(s => s.CreatedAt).Select(s => s.Id).FirstOrDefaultAsync(ct);
        if (subId == Guid.Empty) throw new DomainException("There is no active subscription; start a checkout instead.", "no_subscription");
        var sub = await subs.GetRequiredAsync(subId, ct);
        var plan = await db.Query<Plan>().Include(p => p.Prices).FirstOrDefaultAsync(p => p.Code == c.PlanCode.ToLower() && p.IsActive, ct) ?? throw new NotFoundException("Plan", c.PlanCode);
        if (plan.Id == sub.PlanId && c.Cycle == sub.BillingCycle) throw new ConflictException("You are already on this plan.");

        var employees = await BillingRules.ActiveEmployeesAsync(db, ct);
        if (!plan.IsUnlimitedEmployees && employees > plan.MaxEmployees)
            throw new DomainException($"You have {employees} active employees; {plan.Name} allows {plan.MaxEmployees}.", "plan_limit");
        var activeUsers = await users.CountActiveUsersAsync(ct);
        if (plan.MaxUsers > 0 && activeUsers > plan.MaxUsers)
            throw new DomainException($"You have {activeUsers} active users; {plan.Name} allows {plan.MaxUsers}.", "plan_limit");
        if (plan.StorageGb > 0 && t.StorageUsedBytes > plan.StorageGb * 1024L * 1024 * 1024)
            throw new DomainException($"Your storage use exceeds the {plan.StorageGb} GB included in {plan.Name}.", "plan_limit");

        var now = clock.UtcNow;
        // Paid through Razorpay: there is no stored card to charge, so the plan changes once the prorated invoice has been paid.
        var byRazorpay = sub.ExternalCustomerId is null && razorpay.Supports(sub.Currency);
        if (byRazorpay)
        {
            await BillingRules.VoidPendingAsync(sub, invoices, ct);
            if (sub.QuotePlanChange(plan, c.Cycle, now) is > 0 and var due)
            {
                var upgrade = Invoice.Create(tenantId, sub.Id, await BillingRules.NextInvoiceNumberAsync(db, now, ct), sub.Currency, BillingRules.TaxRateFor(t.PrimaryCountryCode), now, 7);
                upgrade.AddLine($"Upgrade to {plan.Name} (prorated)", 1, due);
                upgrade.Finalize();
                if (RazorpayAmounts.ToMinor(upgrade.Total, upgrade.Currency) >= RazorpayAmounts.Minimum)
                {
                    await invoices.AddAsync(upgrade, ct);
                    sub.SetPendingPurchase(plan, c.Cycle, upgrade.Id, prorated: true);
                    return new ChangePlanResultDto(plan.Code, c.Cycle, due, sub.Currency, upgrade.Id, true);
                }
            }
        }
        var proration = sub.ChangePlan(plan, c.Cycle, now);
        Guid? invoiceId = null;
        if (proration != 0)
        {
            var inv = Invoice.Create(tenantId, sub.Id, await BillingRules.NextInvoiceNumberAsync(db, now, ct), sub.Currency, BillingRules.TaxRateFor(t.PrimaryCountryCode), now, 0);
            inv.AddLine(proration > 0 ? $"Upgrade to {plan.Name} (prorated)" : $"Credit for unused time on previous plan", 1, proration);
            inv.Finalize();
            await invoices.AddAsync(inv, ct);
            invoiceId = inv.Id;
            if (sub.ExternalCustomerId is null && !byRazorpay) throw new DomainException("No payment method on file; complete a checkout first.", "no_payment_method");
            if (proration > 0 && byRazorpay) inv.MarkPaid(null, now); // Below the smallest amount Razorpay takes: waived.
            else if (proration > 0)
            {
                var charge = await payments.ChargeAsync(sub.ExternalCustomerId!, inv.Total, inv.Currency, inv.Lines.First().Description, $"inv-{inv.Id}", ct);
                if (!charge.Succeeded) throw new DomainException($"Payment failed: {charge.Error}", "payment_failed");
                inv.MarkPaid(charge.PaymentId, now);
            }
            else
            {
                var lastPaid = await db.Query<Invoice>().Where(i => i.Status == InvoiceStatus.Paid && i.ExternalPaymentId != null && i.Total > 0)
                    .OrderByDescending(i => i.PaidAt).FirstOrDefaultAsync(ct);
                var refundAmount = Math.Min(-inv.Total, lastPaid?.Total ?? 0);
                if (lastPaid is not null && refundAmount > 0)
                {
                    var refund = lastPaid.PaymentOrderId is not null
                        ? await razorpay.RefundAsync(lastPaid.ExternalPaymentId!, refundAmount, inv.Currency, $"ref-{inv.Id}", ct)
                        : await payments.RefundAsync(lastPaid.ExternalPaymentId!, refundAmount, inv.Currency, $"ref-{inv.Id}", ct);
                    if (!refund.Succeeded) throw new DomainException($"Refund failed: {refund.Error}", "refund_failed");
                    inv.MarkPaid(refund.PaymentId, now);
                }
                else inv.MarkPaid(null, now);
            }
        }
        await cache.RemoveByPrefixAsync($"t:{tenantId}:", ct);
        return new ChangePlanResultDto(plan.Code, c.Cycle, proration, sub.Currency, invoiceId);
    }
}

[RequirePermission(Permissions.Tenant.Billing)]
public sealed record CancelSubscriptionCommand(bool AtPeriodEnd, string? Reason) : ICommand;

internal sealed class CancelSubscriptionHandler(IRepository<Subscription> subs, IRepository<Tenant> tenants, IReadStore db, ITenantContext tenant, ICacheService cache, IClock clock)
    : IRequestHandler<CancelSubscriptionCommand>
{
    public async Task Handle(CancelSubscriptionCommand c, CancellationToken ct)
    {
        var tenantId = tenant.RequireTenantId();
        var subId = await db.Query<Subscription>().Where(s => s.Status != SubscriptionStatus.Cancelled && s.Status != SubscriptionStatus.Expired)
            .OrderByDescending(s => s.CreatedAt).Select(s => s.Id).FirstOrDefaultAsync(ct);
        if (subId == Guid.Empty) throw new NotFoundException("Subscription", tenantId);
        var sub = await subs.GetRequiredAsync(subId, ct);
        var atPeriodEnd = c.AtPeriodEnd && sub.Status == SubscriptionStatus.Active;
        sub.Cancel(atPeriodEnd, clock.UtcNow);
        if (!atPeriodEnd) (await tenants.GetRequiredAsync(tenantId, ct)).Cancel();
        await cache.RemoveByPrefixAsync($"t:{tenantId}:", ct);
    }
}

public sealed record RazorpayOrderDto(string OrderId, long Amount, string Currency, string KeyId, string InvoiceNumber);

/// <summary>Creates the Razorpay order for an open invoice, or returns the one it already has. The amount is the invoice total, never one sent by the browser.</summary>
[RequirePermission(Permissions.Tenant.Billing)]
public sealed record CreateRazorpayOrderCommand(Guid InvoiceId) : ICommand<RazorpayOrderDto>;

internal sealed class CreateRazorpayOrderHandler(IRepository<Invoice> invoices, IRazorpayCheckout razorpay) : IRequestHandler<CreateRazorpayOrderCommand, RazorpayOrderDto>
{
    public async Task<RazorpayOrderDto> Handle(CreateRazorpayOrderCommand c, CancellationToken ct)
    {
        var inv = await invoices.GetRequiredAsync(c.InvoiceId, ct);
        if (inv.Status != InvoiceStatus.Open) throw new DomainException("This invoice cannot be paid.", "invoice_not_payable");
        if (!razorpay.Supports(inv.Currency)) throw new DomainException($"Razorpay is not set up for {inv.Currency}.", "razorpay_unavailable");
        // One order per invoice: Razorpay accepts a single successful payment per order, so a second click cannot charge twice.
        if (inv.PaymentOrderId is { } existing) return new RazorpayOrderDto(existing, RazorpayAmounts.ToMinor(inv.Total, inv.Currency), inv.Currency, razorpay.KeyId!, inv.Number);
        var order = await razorpay.CreateOrderAsync(inv.Total, inv.Currency, inv.Id.ToString("N"), ct);
        inv.AttachPaymentOrder(order.Id);
        return new RazorpayOrderDto(order.Id, order.Amount, order.Currency, razorpay.KeyId!, inv.Number);
    }
}

public static class RazorpayAmounts
{
    /// <summary>Razorpay's smallest payment: 100 paise.</summary>
    public const long Minimum = 100;
    private static readonly HashSet<string> ZeroDecimal = new(StringComparer.OrdinalIgnoreCase) { "BIF", "CLP", "DJF", "GNF", "JPY", "KMF", "KRW", "PYG", "RWF", "UGX", "VND", "VUV", "XAF", "XOF", "XPF" };
    private static readonly HashSet<string> ThreeDecimal = new(StringComparer.OrdinalIgnoreCase) { "BHD", "JOD", "KWD", "OMR", "TND" };

    /// <summary>The amount in the smallest unit (paise). Three-decimal currencies end in a zero, as Razorpay asks.</summary>
    public static long ToMinor(decimal amount, string currency) => ZeroDecimal.Contains(currency) ? (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero)
        : (long)Math.Round(amount * 100, 0, MidpointRounding.AwayFromZero) * (ThreeDecimal.Contains(currency) ? 10 : 1);
}

/// <summary>Confirms a payment made in the Razorpay window. The invoice is paid only when the signature is genuine and the order belongs to the invoice.</summary>
[RequirePermission(Permissions.Tenant.Billing)]
public sealed record VerifyRazorpayPaymentCommand(Guid InvoiceId, string? RazorpayOrderId, string? RazorpayPaymentId, string? RazorpaySignature) : ICommand;

public sealed class VerifyRazorpayPaymentValidator : AbstractValidator<VerifyRazorpayPaymentCommand>
{
    public VerifyRazorpayPaymentValidator()
    {
        RuleFor(x => x.RazorpayOrderId).NotEmpty().MaximumLength(64);
        RuleFor(x => x.RazorpayPaymentId).NotEmpty().MaximumLength(64);
        RuleFor(x => x.RazorpaySignature).NotEmpty().MaximumLength(256);
    }
}

internal sealed class VerifyRazorpayPaymentHandler(IReadStore db, IRazorpayCheckout razorpay, ISender sender) : IRequestHandler<VerifyRazorpayPaymentCommand>
{
    public async Task Handle(VerifyRazorpayPaymentCommand c, CancellationToken ct)
    {
        var inv = await db.Query<Invoice>().FirstOrDefaultAsync(i => i.Id == c.InvoiceId, ct) ?? throw new NotFoundException("Invoice", c.InvoiceId);
        if (inv.PaymentOrderId is null || inv.PaymentOrderId != c.RazorpayOrderId || !razorpay.IsAuthentic(c.RazorpayOrderId!, c.RazorpayPaymentId!, c.RazorpaySignature!))
            throw new DomainException("The payment could not be verified. The invoice was not marked as paid.", "payment_signature_invalid");
        if (inv.Status == InvoiceStatus.Paid) return;
        // Same path as a provider webhook: marks the invoice paid and activates or renews the subscription.
        await sender.Send(new HandlePaymentWebhookCommand(new PaymentWebhookEvent($"razorpay:{c.RazorpayPaymentId}", PaymentWebhookType.PaymentSucceeded, null, c.RazorpayPaymentId,
            inv.Id.ToString(), inv.Total, inv.Currency, null)), ct);
    }
}

/// <summary>Payment-provider webhook (already signature-verified by the API adapter).</summary>
[AllowWithoutTenant, AllowAnonymousRequest]
public sealed record HandlePaymentWebhookCommand(PaymentWebhookEvent Event) : ICommand<bool>;

internal sealed class HandlePaymentWebhookHandler(IRepository<Invoice> invoices, IRepository<Subscription> subs, IRepository<Tenant> tenants, IReadStore db, ITenantContext tenantContext,
    ICacheService cache, IUnitOfWork uow, IClock clock) : IRequestHandler<HandlePaymentWebhookCommand, bool>
{
    public async Task<bool> Handle(HandlePaymentWebhookCommand c, CancellationToken ct)
    {
        var e = c.Event;
        var dedupeKey = $"payhook:{e.EventId}";
        if (await cache.GetAsync<string>(dedupeKey, ct) is not null) return false;
        if (!Guid.TryParse(e.Reference, out var invoiceId)) return false;
        var owner = await db.QueryAllTenants<Invoice>().Where(i => i.Id == invoiceId).Select(i => (Guid?)i.TenantId).FirstOrDefaultAsync(ct);
        if (owner is not { } tenantId) return false;

        using (tenantContext.BeginScope(tenantId))
        {
            var inv = await invoices.GetRequiredAsync(invoiceId, ct);
            var sub = await subs.GetRequiredAsync(inv.SubscriptionId, ct);
            var tenant = await tenants.GetRequiredAsync(tenantId, ct);
            var now = clock.UtcNow;
            switch (e.Type)
            {
                case PaymentWebhookType.CheckoutCompleted:
                case PaymentWebhookType.PaymentSucceeded:
                    if (inv.Status != InvoiceStatus.Paid) inv.MarkPaid(e.PaymentId, now);
                    if (sub.PendingPlanId is { } pendingPlanId && (sub.PendingInvoiceId is null || sub.PendingInvoiceId == inv.Id))
                    {
                        var plan = await db.Query<Plan>().Include(p => p.Prices).FirstAsync(p => p.Id == pendingPlanId, ct);
                        sub.CompletePendingPurchase(plan, now);
                    }
                    else if (sub.Status == SubscriptionStatus.PastDue) sub.Renew(now);
                    if (e.CustomerId is not null) sub.LinkExternal(e.CustomerId, sub.ExternalSubscriptionId);
                    else if (inv.PaymentOrderId is not null) sub.UnlinkExternal();
                    if (tenant.Status is not TenantStatus.Cancelled and not TenantStatus.Onboarding) tenant.Activate();
                    break;
                case PaymentWebhookType.PaymentFailed:
                    if (inv.Status != InvoiceStatus.Paid)
                    {
                        sub.MarkPastDue();
                        tenant.MarkPastDue();
                    }
                    break;
                case PaymentWebhookType.Refunded:
                    break;
            }
            await uow.SaveChangesAsync(ct);
            await cache.RemoveByPrefixAsync($"t:{tenantId}:", ct);
            await cache.RemoveAsync($"tenant:sub:{tenant.Subdomain}", ct);
            await cache.RemoveAsync($"tenant:id:{tenant.Id}", ct);
        }
        await cache.SetAsync(dedupeKey, "1", TimeSpan.FromDays(7), ct);
        return true;
    }
}

/// <summary>Daily billing cycle: trial expiry, renewals with off-session charges, dunning and suspension.</summary>
public sealed class BillingJob(IReadStore db, IRepository<Subscription> subs, IRepository<Invoice> invoices, IRepository<Tenant> tenants, ITenantContext tenantContext,
    IPaymentGateway payments, IUnitOfWork uow, ICacheService cache, INotificationService notifications, IUserDirectory users, IClock clock,
    Microsoft.Extensions.Logging.ILogger<BillingJob> logger)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var due = await db.QueryAllTenants<Subscription>()
            .Where(s => (s.Status == SubscriptionStatus.Trialing && s.TrialEndsAt <= now)
                     || ((s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.PastDue) && s.CurrentPeriodEnd <= now)
                     || s.Status == SubscriptionStatus.PastDue)
            .Select(s => new { s.Id, s.TenantId }).ToListAsync(ct);
        foreach (var item in due)
        {
            try
            {
                using (tenantContext.BeginScope(item.TenantId)) await ProcessAsync(item.Id, ct);
            }
            catch (Exception ex) { logger.LogError(ex, "Billing failed for subscription {SubscriptionId}", item.Id); }
        }
    }

    private async Task ProcessAsync(Guid subscriptionId, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var sub = await subs.GetRequiredAsync(subscriptionId, ct);
        var tenant = await tenants.GetRequiredAsync(sub.TenantId, ct);
        if (tenant.Status == TenantStatus.Cancelled) return;

        if (sub.Status == SubscriptionStatus.Trialing)
        {
            sub.Expire();
            tenant.Suspend("Trial ended – choose a plan to continue.", now);
            await NotifyAdminsAsync(sub.TenantId, "billing.trial.ended", new Dictionary<string, string>(), ct);
        }
        else if (sub.CancelAtPeriodEnd && sub.CurrentPeriodEnd <= now)
        {
            sub.Cancel(false, now);
            tenant.Cancel();
        }
        else if (sub.CurrentPeriodEnd <= now && sub.Status == SubscriptionStatus.Active)
        {
            await RenewAsync(sub, tenant, now, ct);
        }
        else if (sub.Status == SubscriptionStatus.PastDue)
        {
            var open = await db.Query<Invoice>().Include(i => i.Lines).Where(i => i.SubscriptionId == sub.Id && i.Status == InvoiceStatus.Open)
                .OrderBy(i => i.IssuedAt).FirstOrDefaultAsync(ct);
            if (open is null) { sub.Renew(now); tenant.Activate(); }
            else if (open.DueAt.AddDays(BillingRules.GraceDaysBeforeSuspension) <= now)
            {
                if (tenant.Status != TenantStatus.Suspended) tenant.Suspend("Payment overdue.", now);
            }
            else if ((now - open.IssuedAt).Days % 3 == 0 && sub.ExternalCustomerId is not null)
            {
                var tracked = await invoices.GetRequiredAsync(open.Id, ct);
                var charge = await payments.ChargeAsync(sub.ExternalCustomerId, tracked.Total, tracked.Currency, $"Invoice {tracked.Number}", $"inv-{tracked.Id}-{now:yyyyMMdd}", ct);
                if (charge.Succeeded) { tracked.MarkPaid(charge.PaymentId, now); sub.Renew(now); tenant.Activate(); }
            }
        }
        await uow.SaveChangesAsync(ct);
        await cache.RemoveByPrefixAsync($"t:{sub.TenantId}:", ct);
        await cache.RemoveAsync($"tenant:sub:{tenant.Subdomain}", ct);
        await cache.RemoveAsync($"tenant:id:{tenant.Id}", ct);
    }

    private async Task RenewAsync(Subscription sub, Tenant tenant, DateTime now, CancellationToken ct)
    {
        if (sub.PendingProrated) await BillingRules.VoidPendingAsync(sub, invoices, ct); // Prorated for a period that has now ended.
        var plan = await db.Query<Plan>().Include(p => p.Prices).FirstAsync(p => p.Id == sub.PlanId, ct);
        var employees = await BillingRules.ActiveEmployeesAsync(db, ct);
        if (employees > sub.Seats) sub.UpdateSeats(plan.IsUnlimitedEmployees ? employees : Math.Min(employees, plan.MaxEmployees), plan);
        var inv = Invoice.Create(sub.TenantId, sub.Id, await BillingRules.NextInvoiceNumberAsync(db, now, ct), sub.Currency, BillingRules.TaxRateFor(tenant.PrimaryCountryCode), now, 7);
        var periodEnd = (sub.CurrentPeriodEnd > now ? sub.CurrentPeriodEnd : now).AddMonths((int)sub.BillingCycle);
        inv.AddLine($"{plan.Name} – {sub.BillingCycle} ({sub.Seats} employees) until {periodEnd:yyyy-MM-dd}", sub.Seats, sub.UnitPrice);
        inv.Finalize();
        await invoices.AddAsync(inv, ct);
        if (sub.ExternalCustomerId is null)
        {
            sub.MarkPastDue(); tenant.MarkPastDue();
            await NotifyAdminsAsync(sub.TenantId, "billing.payment.failed", new Dictionary<string, string> { ["invoice"] = inv.Number, ["reason"] = "No payment method on file" }, ct);
            return;
        }
        var charge = await payments.ChargeAsync(sub.ExternalCustomerId, inv.Total, inv.Currency, $"Invoice {inv.Number}", $"inv-{inv.Id}", ct);
        if (charge.Succeeded) { inv.MarkPaid(charge.PaymentId, now); sub.Renew(now); }
        else
        {
            sub.MarkPastDue(); tenant.MarkPastDue();
            await NotifyAdminsAsync(sub.TenantId, "billing.payment.failed", new Dictionary<string, string> { ["invoice"] = inv.Number, ["reason"] = charge.Error ?? "" }, ct);
        }
    }

    private async Task NotifyAdminsAsync(Guid tenantId, string code, Dictionary<string, string> data, CancellationToken ct)
    {
        var admins = await db.Query<UserGroupMember>()
            .Where(m => db.Query<UserGroup>().Any(g => g.Id == m.UserGroupId && g.Permissions.Any(p => p.PermissionCode == Permissions.Tenant.Billing)))
            .Select(m => m.UserId).Distinct().Take(20).ToListAsync(ct);
        var directory = await users.GetManyAsync(admins, ct);
        var ids = directory.Where(u => u.IsActive).Select(u => u.UserId).ToList();
        if (ids.Count > 0) await notifications.NotifyAsync(new NotificationRequest(tenantId, ids, code, data, "/settings/billing"), ct);
    }
}
