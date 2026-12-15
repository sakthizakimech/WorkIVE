using System.Globalization;
using System.Text.RegularExpressions;
using HCM.Application.Common.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Stripe;
using Stripe.Checkout;

namespace HCM.Infrastructure.Integrations;

/// <summary>Verifies and normalises a provider webhook. Returns null for events the platform does not handle.</summary>
public interface IPaymentWebhookParser
{
    Task<PaymentWebhookEvent?> ParseAsync(string payload, string? signatureHeader, CancellationToken ct);
}

/// <summary>Stripe implementation: customers, off-session charges against the saved card, hosted checkout and refunds.</summary>
public sealed partial class StripePaymentGateway(IConfiguration configuration, ILogger<StripePaymentGateway> logger) : IPaymentGateway, IPaymentWebhookParser
{
    private static readonly HashSet<string> ZeroDecimal = new(StringComparer.OrdinalIgnoreCase)
        { "BIF", "CLP", "DJF", "GNF", "JPY", "KMF", "KRW", "MGA", "PYG", "RWF", "UGX", "VND", "VUV", "XAF", "XOF", "XPF" };
    private static readonly HashSet<string> ThreeDecimal = new(StringComparer.OrdinalIgnoreCase) { "BHD", "JOD", "KWD", "OMR", "TND" };

    private readonly StripeClient _client = new(configuration["Payments:Stripe:SecretKey"] ?? throw new InvalidOperationException("Payments:Stripe:SecretKey is not configured."));

    public async Task<string> EnsureCustomerAsync(Guid tenantId, string name, string? email, string? existingCustomerId, CancellationToken ct)
    {
        var service = new CustomerService(_client);
        if (!string.IsNullOrEmpty(existingCustomerId))
        {
            try
            {
                var existing = await service.GetAsync(existingCustomerId, cancellationToken: ct);
                if (existing is { Deleted: not true }) return existing.Id;
            }
            catch (StripeException ex) when (ex.StripeError?.Code == "resource_missing")
            {
                logger.LogWarning("Stripe customer {Customer} no longer exists; creating a new one", existingCustomerId);
            }
        }
        var customer = await service.CreateAsync(new CustomerCreateOptions
        {
            Name = name, Email = email, Metadata = new Dictionary<string, string> { ["tenantId"] = tenantId.ToString() }
        }, new RequestOptions { IdempotencyKey = $"cust-{tenantId:N}" }, ct);
        return customer.Id;
    }

    public async Task<PaymentChargeResult> ChargeAsync(string customerId, decimal amount, string currency, string description, string idempotencyKey, CancellationToken ct)
    {
        try
        {
            var customer = await new CustomerService(_client).GetAsync(customerId, cancellationToken: ct);
            var paymentMethod = customer.InvoiceSettings?.DefaultPaymentMethodId;
            if (string.IsNullOrEmpty(paymentMethod)) return new PaymentChargeResult(false, null, "No saved payment method.");
            var metadata = new Dictionary<string, string>();
            if (ReferenceOf(idempotencyKey) is { } reference) metadata["reference"] = reference;
            var intent = await new PaymentIntentService(_client).CreateAsync(new PaymentIntentCreateOptions
            {
                Customer = customerId, Amount = ToMinor(amount, currency), Currency = currency.ToLowerInvariant(), Description = description,
                PaymentMethod = paymentMethod, Confirm = true, OffSession = true, Metadata = metadata
            }, new RequestOptions { IdempotencyKey = idempotencyKey }, ct);
            return intent.Status == "succeeded"
                ? new PaymentChargeResult(true, intent.Id, null)
                : new PaymentChargeResult(false, intent.Id, $"Payment status: {intent.Status}");
        }
        catch (StripeException ex)
        {
            logger.LogWarning("Stripe charge failed for {Customer}: {Code}", customerId, ex.StripeError?.Code);
            return new PaymentChargeResult(false, ex.StripeError?.PaymentIntent?.Id, ex.StripeError?.Message ?? ex.Message);
        }
    }

    public async Task<PaymentCheckoutResult> CreateCheckoutAsync(string customerId, decimal amount, string currency, string description, string reference,
        string successUrl, string cancelUrl, CancellationToken ct)
    {
        var metadata = new Dictionary<string, string> { ["reference"] = reference };
        var session = await new SessionService(_client).CreateAsync(new SessionCreateOptions
        {
            Mode = "payment", Customer = customerId, ClientReferenceId = reference, SuccessUrl = successUrl, CancelUrl = cancelUrl, Metadata = metadata,
            PaymentIntentData = new SessionPaymentIntentDataOptions { SetupFutureUsage = "off_session", Description = description, Metadata = metadata },
            LineItems =
            [
                new SessionLineItemOptions
                {
                    Quantity = 1,
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = currency.ToLowerInvariant(), UnitAmount = ToMinor(amount, currency),
                        ProductData = new SessionLineItemPriceDataProductDataOptions { Name = description }
                    }
                }
            ]
        }, new RequestOptions { IdempotencyKey = $"chk-{reference}-{ToMinor(amount, currency)}" }, ct);
        return new PaymentCheckoutResult(session.Id, session.Url);
    }

    public async Task<PaymentChargeResult> RefundAsync(string paymentId, decimal amount, string currency, string idempotencyKey, CancellationToken ct)
    {
        try
        {
            var refund = await new RefundService(_client).CreateAsync(new RefundCreateOptions { PaymentIntent = paymentId, Amount = ToMinor(amount, currency) },
                new RequestOptions { IdempotencyKey = idempotencyKey }, ct);
            return new PaymentChargeResult(refund.Status is "succeeded" or "pending", refund.Id, refund.Status is "failed" or "canceled" ? $"Refund {refund.Status}" : null);
        }
        catch (StripeException ex)
        {
            return new PaymentChargeResult(false, null, ex.StripeError?.Message ?? ex.Message);
        }
    }

    public async Task<PaymentWebhookEvent?> ParseAsync(string payload, string? signatureHeader, CancellationToken ct)
    {
        var secret = configuration["Payments:Stripe:WebhookSecret"] ?? throw new InvalidOperationException("Payments:Stripe:WebhookSecret is not configured.");
        Event evt;
        try
        {
            evt = EventUtility.ConstructEvent(payload, signatureHeader, secret, tolerance: 300, throwOnApiVersionMismatch: false);
        }
        catch (StripeException)
        {
            throw new UnauthorizedAccessException("Invalid payment webhook signature.");
        }
        switch (evt.Data.Object)
        {
            case Session s when evt.Type == EventTypes.CheckoutSessionCompleted && s.PaymentStatus == "paid":
                await SaveDefaultPaymentMethodAsync(s.CustomerId, s.PaymentIntentId, ct);
                return new PaymentWebhookEvent(evt.Id, PaymentWebhookType.CheckoutCompleted, s.CustomerId, s.PaymentIntentId,
                    s.ClientReferenceId ?? s.Metadata?.GetValueOrDefault("reference"), FromMinor(s.AmountTotal ?? 0, s.Currency), (s.Currency ?? "").ToUpperInvariant(), null);
            case PaymentIntent pi when evt.Type == EventTypes.PaymentIntentSucceeded:
                return new PaymentWebhookEvent(evt.Id, PaymentWebhookType.PaymentSucceeded, pi.CustomerId, pi.Id, pi.Metadata?.GetValueOrDefault("reference"),
                    FromMinor(pi.AmountReceived, pi.Currency), pi.Currency.ToUpperInvariant(), null);
            case PaymentIntent pi when evt.Type == EventTypes.PaymentIntentPaymentFailed:
                return new PaymentWebhookEvent(evt.Id, PaymentWebhookType.PaymentFailed, pi.CustomerId, pi.Id, pi.Metadata?.GetValueOrDefault("reference"),
                    FromMinor(pi.Amount, pi.Currency), pi.Currency.ToUpperInvariant(), pi.LastPaymentError?.Message);
            case Charge ch when evt.Type == EventTypes.ChargeRefunded:
                return new PaymentWebhookEvent(evt.Id, PaymentWebhookType.Refunded, ch.CustomerId, ch.PaymentIntentId, ch.Metadata?.GetValueOrDefault("reference"),
                    FromMinor(ch.AmountRefunded, ch.Currency), ch.Currency.ToUpperInvariant(), null);
            default:
                return null;
        }
    }

    private async Task SaveDefaultPaymentMethodAsync(string? customerId, string? paymentIntentId, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(customerId) || string.IsNullOrEmpty(paymentIntentId)) return;
        try
        {
            var intent = await new PaymentIntentService(_client).GetAsync(paymentIntentId, cancellationToken: ct);
            if (string.IsNullOrEmpty(intent.PaymentMethodId)) return;
            await new CustomerService(_client).UpdateAsync(customerId, new CustomerUpdateOptions
            {
                InvoiceSettings = new CustomerInvoiceSettingsOptions { DefaultPaymentMethod = intent.PaymentMethodId }
            }, cancellationToken: ct);
        }
        catch (StripeException ex)
        {
            // Renewals will fall back to checkout links; the payment itself is already recorded.
            logger.LogWarning(ex, "Could not save default payment method for {Customer}", customerId);
        }
    }

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex GuidPattern();

    /// <summary>Charges are keyed "inv-{invoiceId}[-suffix]"; the invoice id becomes the webhook reference.</summary>
    private static string? ReferenceOf(string idempotencyKey) => GuidPattern().Match(idempotencyKey) is { Success: true } m ? m.Value : null;

    internal static long ToMinor(decimal amount, string currency)
    {
        if (ZeroDecimal.Contains(currency)) return (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero);
        // Stripe expects three-decimal currencies in thousandths, rounded to a multiple of ten.
        if (ThreeDecimal.Contains(currency)) return (long)Math.Round(amount * 100, 0, MidpointRounding.AwayFromZero) * 10;
        return (long)Math.Round(amount * 100, 0, MidpointRounding.AwayFromZero);
    }

    internal static decimal FromMinor(long minor, string? currency) =>
        currency is not null && ZeroDecimal.Contains(currency) ? minor : currency is not null && ThreeDecimal.Contains(currency) ? minor / 1000m : minor / 100m;
}

/// <summary>Development gateway used when Stripe is not configured: charges succeed immediately and checkout returns straight to the success URL.</summary>
public sealed class DevelopmentPaymentGateway(ILogger<DevelopmentPaymentGateway> logger) : IPaymentGateway, IPaymentWebhookParser
{
    public Task<string> EnsureCustomerAsync(Guid tenantId, string name, string? email, string? existingCustomerId, CancellationToken ct) =>
        Task.FromResult(existingCustomerId ?? $"dev_cus_{tenantId:N}");

    public Task<PaymentChargeResult> ChargeAsync(string customerId, decimal amount, string currency, string description, string idempotencyKey, CancellationToken ct)
    {
        logger.LogInformation("Development charge {Amount} {Currency} for {Customer}: {Description}", amount.ToString(CultureInfo.InvariantCulture), currency, customerId, description);
        return Task.FromResult(new PaymentChargeResult(true, $"dev_pi_{Guid.NewGuid():N}", null));
    }

    public Task<PaymentCheckoutResult> CreateCheckoutAsync(string customerId, decimal amount, string currency, string description, string reference, string successUrl, string cancelUrl, CancellationToken ct)
    {
        var separator = successUrl.Contains('?') ? '&' : '?';
        return Task.FromResult(new PaymentCheckoutResult($"dev_cs_{reference}", $"{successUrl}{separator}devCheckout={Uri.EscapeDataString(reference)}"));
    }

    public Task<PaymentChargeResult> RefundAsync(string paymentId, decimal amount, string currency, string idempotencyKey, CancellationToken ct) =>
        Task.FromResult(new PaymentChargeResult(true, $"dev_re_{Guid.NewGuid():N}", null));

    /// <summary>Accepts JSON {"eventId","type","reference","customerId","amount","currency"} for local testing of the webhook flow.</summary>
    public Task<PaymentWebhookEvent?> ParseAsync(string payload, string? signatureHeader, CancellationToken ct)
    {
        var doc = System.Text.Json.JsonDocument.Parse(payload).RootElement;
        string? S(string n) => doc.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
        var type = Enum.TryParse<PaymentWebhookType>(S("type"), true, out var t) ? t : PaymentWebhookType.CheckoutCompleted;
        var amount = doc.TryGetProperty("amount", out var a) && a.TryGetDecimal(out var d) ? d : 0m;
        return Task.FromResult<PaymentWebhookEvent?>(new PaymentWebhookEvent(S("eventId") ?? Guid.NewGuid().ToString(), type, S("customerId"), S("paymentId") ?? $"dev_pi_{Guid.NewGuid():N}",
            S("reference"), amount, S("currency") ?? "USD", S("failureReason")));
    }
}
