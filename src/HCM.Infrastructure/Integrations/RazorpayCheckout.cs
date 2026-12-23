using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using HCM.Application.Common.Abstractions;
using HCM.Application.Features.Tenancy;
using HCM.Domain.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace HCM.Infrastructure.Integrations;

/// <summary>Razorpay orders API and signature check. Keys come from configuration (Payments:Razorpay:*) or RAZORPAY_KEY_ID / RAZORPAY_KEY_SECRET.</summary>
public sealed class RazorpayCheckout(HttpClient http, IConfiguration configuration, ILogger<RazorpayCheckout> logger) : IRazorpayCheckout
{
    private static readonly Uri OrdersUrl = new("https://api.razorpay.com/v1/orders");

    private sealed record OrderResponse([property: JsonPropertyName("id")] string? Id, [property: JsonPropertyName("amount")] long Amount, [property: JsonPropertyName("currency")] string? Currency);

    public string? KeyId => Setting("KeyId", "RAZORPAY_KEY_ID");
    private string? KeySecret => Setting("KeySecret", "RAZORPAY_KEY_SECRET");

    private string? Setting(string key, string environmentName)
    {
        var value = configuration[$"Payments:Razorpay:{key}"];
        if (string.IsNullOrWhiteSpace(value)) value = configuration[environmentName];
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public bool Supports(string currency) => KeyId is not null && KeySecret is not null
        && (configuration["Payments:Razorpay:Currencies"] ?? "INR").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Contains(currency, StringComparer.OrdinalIgnoreCase);

    public async Task<RazorpayOrder> CreateOrderAsync(decimal amount, string currency, string receipt, CancellationToken ct)
    {
        var minor = RazorpayAmounts.ToMinor(amount, currency);
        if (minor < RazorpayAmounts.Minimum) throw new DomainException("The amount is below the smallest payment Razorpay accepts.", "payment_amount_too_small");
        using var request = Request(OrdersUrl, new { amount = minor, currency = currency.ToUpperInvariant(), receipt });
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                logger.LogError("Razorpay refused the API key");
                throw new DomainException("The payment provider refused the API key.", "payment_auth_failed");
            }
            if (response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<OrderResponse>(ct) is { Id: { Length: > 0 } id } order && order.Amount == minor)
                return new RazorpayOrder(id, order.Amount, order.Currency ?? currency);
            logger.LogError("Razorpay order failed: {Status} {Body}", (int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Razorpay could not be reached");
        }
        throw new DomainException("The payment could not be started. Try again in a moment.", "payment_provider_error");
    }

    public async Task<PaymentChargeResult> RefundAsync(string paymentId, decimal amount, string currency, string idempotencyKey, CancellationToken ct)
    {
        using var request = Request(new Uri($"https://api.razorpay.com/v1/payments/{Uri.EscapeDataString(paymentId)}/refund"), new { amount = RazorpayAmounts.ToMinor(amount, currency) });
        request.Headers.Add("X-Refund-Idempotency", idempotencyKey);
        using var response = await http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return new PaymentChargeResult(true, (await response.Content.ReadFromJsonAsync<OrderResponse>(ct))?.Id, null);
        logger.LogError("Razorpay refund failed: {Status} {Body}", (int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
        return new PaymentChargeResult(false, null, "Razorpay did not accept the refund.");
    }

    private HttpRequestMessage Request(Uri url, object body) => new(HttpMethod.Post, url)
    {
        Content = JsonContent.Create(body),
        Headers = { Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{KeyId}:{KeySecret}"))) }
    };

    public bool IsAuthentic(string orderId, string paymentId, string signature)
    {
        if (KeySecret is not { } secret) return false;
        var expected = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{orderId}|{paymentId}")));
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(signature));
    }
}
