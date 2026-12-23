using HCM.Domain.Common;

namespace HCM.Domain.Tenancy;

public enum SubscriptionStatus { Trialing = 0, Active = 1, PastDue = 2, Cancelled = 3, Expired = 4 }

public sealed class Subscription : TenantEntity, IAggregateRoot
{
    private Subscription() { }

    public Guid PlanId { get; private set; }
    public BillingCycle BillingCycle { get; private set; }
    public string Currency { get; private set; } = default!;
    public SubscriptionStatus Status { get; private set; }
    public int Seats { get; private set; }
    public decimal UnitPrice { get; private set; }
    public DateTime? TrialEndsAt { get; private set; }
    public DateTime CurrentPeriodStart { get; private set; }
    public DateTime CurrentPeriodEnd { get; private set; }
    public DateTime? CancelledAt { get; private set; }
    public bool CancelAtPeriodEnd { get; private set; }
    public string? ExternalCustomerId { get; private set; }
    public string? ExternalSubscriptionId { get; private set; }
    /// <summary>Plan/cycle being purchased through a checkout that has not been paid yet.</summary>
    public Guid? PendingPlanId { get; private set; }
    public BillingCycle? PendingCycle { get; private set; }
    /// <summary>The invoice whose payment completes the pending purchase; paying any other invoice does not.</summary>
    public Guid? PendingInvoiceId { get; private set; }
    /// <summary>The pending purchase is a prorated plan change within the running period, not a new period.</summary>
    public bool PendingProrated { get; private set; }

    public decimal RecurringAmount => UnitPrice * Seats;
    public decimal MonthlyRecurringRevenue => BillingCycle == BillingCycle.Annual ? RecurringAmount / 12m : RecurringAmount;

    public static Subscription StartTrial(Guid tenantId, Plan plan, string currency, int seats, DateTime now)
    {
        var price = plan.GetPrice(currency);
        var sub = new Subscription
        {
            TenantId = tenantId,
            PlanId = plan.Id,
            BillingCycle = BillingCycle.Monthly,
            Currency = currency.ToUpperInvariant(),
            Seats = Math.Max(1, seats),
            UnitPrice = price.MonthlyPerEmployee,
            Status = plan.TrialDays > 0 ? SubscriptionStatus.Trialing : SubscriptionStatus.Active,
            TrialEndsAt = plan.TrialDays > 0 ? now.AddDays(plan.TrialDays) : null,
            CurrentPeriodStart = now,
            CurrentPeriodEnd = plan.TrialDays > 0 ? now.AddDays(plan.TrialDays) : now.AddMonths(1)
        };
        sub.Raise(new SubscriptionStarted(tenantId, sub.Id, plan.Code));
        return sub;
    }

    public void Activate(BillingCycle cycle, Plan plan, DateTime now)
    {
        BillingCycle = cycle;
        PlanId = plan.Id;
        UnitPrice = plan.GetPrice(Currency).PriceFor(cycle);
        Status = SubscriptionStatus.Active;
        TrialEndsAt = null;
        CurrentPeriodStart = now;
        CurrentPeriodEnd = now.AddMonths((int)cycle);
        Raise(new SubscriptionActivated(TenantId, Id));
    }

    /// <summary>
    /// Changes plan immediately and returns the prorated amount to charge (positive) or credit (negative)
    /// for the remainder of the current period.
    /// </summary>
    public decimal ChangePlan(Plan newPlan, BillingCycle cycle, DateTime now)
    {
        var proration = QuotePlanChange(newPlan, cycle, now);
        if (Status == SubscriptionStatus.Active && cycle != BillingCycle)
        {
            CurrentPeriodStart = now;
            CurrentPeriodEnd = now.AddMonths((int)cycle);
        }
        var oldPlan = PlanId;
        PlanId = newPlan.Id;
        UnitPrice = newPlan.GetPrice(Currency).PriceFor(cycle);
        BillingCycle = cycle;
        Raise(new SubscriptionPlanChanged(TenantId, Id, oldPlan, newPlan.Id, proration));
        return proration;
    }

    /// <summary>What <see cref="ChangePlan"/> would charge or credit, without changing anything.</summary>
    public decimal QuotePlanChange(Plan newPlan, BillingCycle cycle, DateTime now)
    {
        Rule.Ensure(Status is SubscriptionStatus.Active or SubscriptionStatus.Trialing or SubscriptionStatus.PastDue,
            "subscription_inactive", "Only active subscriptions can change plan.");
        var newUnitPrice = newPlan.GetPrice(Currency).PriceFor(cycle);
        decimal proration = 0m;
        if (Status == SubscriptionStatus.Active)
        {
            var totalSeconds = (CurrentPeriodEnd - CurrentPeriodStart).TotalSeconds;
            var remaining = Math.Max(0, (CurrentPeriodEnd - now).TotalSeconds);
            var fraction = totalSeconds <= 0 ? 0m : (decimal)(remaining / totalSeconds);
            if (cycle == BillingCycle)
            {
                proration = Math.Round((newUnitPrice - UnitPrice) * Seats * fraction, 2, MidpointRounding.AwayFromZero);
            }
            else
            {
                // Cycle change: credit unused time, start a fresh period on the new cycle.
                proration = Math.Round(newUnitPrice * Seats - UnitPrice * Seats * fraction, 2, MidpointRounding.AwayFromZero);
            }
        }
        return proration;
    }

    public void UpdateSeats(int seats, Plan plan)
    {
        Rule.Ensure(plan.IsUnlimitedEmployees || seats <= plan.MaxEmployees, "plan_limit",
            $"Plan {plan.Name} allows at most {plan.MaxEmployees} employees.");
        Seats = Math.Max(1, seats);
    }

    public void Renew(DateTime now)
    {
        CurrentPeriodStart = CurrentPeriodEnd > now ? CurrentPeriodEnd : now;
        CurrentPeriodEnd = CurrentPeriodStart.AddMonths((int)BillingCycle);
        Status = SubscriptionStatus.Active;
    }

    public void MarkPastDue() => Status = SubscriptionStatus.PastDue;

    public void Cancel(bool atPeriodEnd, DateTime now)
    {
        CancelAtPeriodEnd = atPeriodEnd;
        CancelledAt = now;
        if (!atPeriodEnd) Status = SubscriptionStatus.Cancelled;
        Raise(new SubscriptionCancelled(TenantId, Id));
    }

    public void Expire() => Status = SubscriptionStatus.Expired;

    public void ExtendTrial(int days, DateTime now)
    {
        Rule.Ensure(Status is SubscriptionStatus.Trialing or SubscriptionStatus.Expired, "not_trial", "Only trials can be extended.");
        var from = TrialEndsAt is { } t && t > now ? t : now;
        TrialEndsAt = from.AddDays(days);
        CurrentPeriodEnd = TrialEndsAt.Value;
        Status = SubscriptionStatus.Trialing;
    }

    public void SetPendingPurchase(Plan plan, BillingCycle cycle, Guid invoiceId, bool prorated = false)
    {
        PendingPlanId = plan.Id; PendingCycle = cycle; PendingInvoiceId = invoiceId; PendingProrated = prorated;
    }

    public void ClearPendingPurchase() { PendingPlanId = null; PendingCycle = null; PendingInvoiceId = null; PendingProrated = false; }

    /// <summary>Activates the plan bought through checkout (webhook confirmed payment).</summary>
    public void CompletePendingPurchase(Plan plan, DateTime now)
    {
        Rule.Ensure(PendingPlanId == plan.Id && PendingCycle is not null, "no_pending_purchase", "There is no pending purchase for this plan.");
        if (PendingProrated) ChangePlan(plan, PendingCycle!.Value, now);
        else Activate(PendingCycle!.Value, plan, now);
        ClearPendingPurchase();
    }

    /// <summary>Forgets the stored payment method, so that later invoices are paid by hand instead of charged to it.</summary>
    public void UnlinkExternal() { ExternalCustomerId = null; ExternalSubscriptionId = null; }

    public void LinkExternal(string customerId, string? subscriptionId)
    {
        ExternalCustomerId = customerId;
        ExternalSubscriptionId = subscriptionId;
    }
}

public sealed record SubscriptionStarted(Guid TenantId, Guid SubscriptionId, string PlanCode) : DomainEvent, IIntegrationEvent;
public sealed record SubscriptionActivated(Guid TenantId, Guid SubscriptionId) : DomainEvent, IIntegrationEvent;
public sealed record SubscriptionPlanChanged(Guid TenantId, Guid SubscriptionId, Guid OldPlanId, Guid NewPlanId, decimal ProrationAmount) : DomainEvent, IIntegrationEvent;
public sealed record SubscriptionCancelled(Guid TenantId, Guid SubscriptionId) : DomainEvent, IIntegrationEvent;

public enum InvoiceStatus { Draft = 0, Open = 1, Paid = 2, Void = 3, Uncollectible = 4 }

public sealed class InvoiceLine : Entity
{
    private InvoiceLine() { }
    internal InvoiceLine(string description, int quantity, decimal unitPrice)
    {
        Description = Guard.NotEmpty(description, nameof(description));
        Quantity = quantity;
        UnitPrice = unitPrice;
    }
    public Guid InvoiceId { get; private set; }
    public string Description { get; private set; } = default!;
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal Amount => Quantity * UnitPrice;
}

public sealed class Invoice : TenantEntity, IAggregateRoot
{
    private readonly List<InvoiceLine> _lines = [];
    private Invoice() { }

    public string Number { get; private set; } = default!;
    public Guid SubscriptionId { get; private set; }
    public string Currency { get; private set; } = default!;
    public InvoiceStatus Status { get; private set; }
    public DateTime IssuedAt { get; private set; }
    public DateTime DueAt { get; private set; }
    public DateTime? PaidAt { get; private set; }
    public decimal TaxRate { get; private set; }
    public decimal Subtotal { get; private set; }
    public decimal TaxAmount { get; private set; }
    public decimal Total { get; private set; }
    public string? ExternalPaymentId { get; private set; }
    /// <summary>Razorpay order created for this invoice. A payment counts only when it was made against this order.</summary>
    public string? PaymentOrderId { get; private set; }
    public IReadOnlyCollection<InvoiceLine> Lines => _lines.AsReadOnly();

    public static Invoice Create(Guid tenantId, Guid subscriptionId, string number, string currency, decimal taxRate, DateTime now, int dueDays = 14) =>
        new()
        {
            TenantId = tenantId, SubscriptionId = subscriptionId, Number = number, Currency = currency,
            TaxRate = taxRate, Status = InvoiceStatus.Draft, IssuedAt = now, DueAt = now.AddDays(dueDays)
        };

    public void AddLine(string description, int quantity, decimal unitPrice)
    {
        Rule.Ensure(Status == InvoiceStatus.Draft, "invoice_finalized", "Only draft invoices can be edited.");
        _lines.Add(new InvoiceLine(description, quantity, unitPrice));
        Recalculate();
    }

    private void Recalculate()
    {
        Subtotal = Math.Round(_lines.Sum(l => l.Amount), 2);
        TaxAmount = Math.Round(Subtotal * TaxRate, 2, MidpointRounding.AwayFromZero);
        Total = Subtotal + TaxAmount;
    }

    public void Finalize()
    {
        Rule.Ensure(_lines.Count > 0, "invoice_empty", "Invoice must have at least one line.");
        Status = InvoiceStatus.Open;
    }

    public void AttachPaymentOrder(string orderId)
    {
        Rule.Ensure(Status == InvoiceStatus.Open, "invoice_not_payable", "This invoice cannot be paid.");
        PaymentOrderId = Guard.NotEmpty(orderId, nameof(orderId), 64);
    }

    public void MarkPaid(string? paymentId, DateTime now)
    {
        Status = InvoiceStatus.Paid;
        PaidAt = now;
        ExternalPaymentId = paymentId;
        Raise(new InvoicePaid(TenantId, Id, Total, Currency));
    }

    public void Void() => Status = InvoiceStatus.Void;
}

public sealed record InvoicePaid(Guid TenantId, Guid InvoiceId, decimal Amount, string Currency) : DomainEvent, IIntegrationEvent;
