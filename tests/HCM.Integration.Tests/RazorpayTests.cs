using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HCM.Integration.Tests;

/// <summary>Stands in for api.razorpay.com: answers like the orders API and records what was asked.</summary>
public sealed class RazorpayStub : HttpMessageHandler
{
    public const string Secret = "integration-secret";
    public static HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public static List<JsonElement> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
        Requests.Add(body);
        if (Status != HttpStatusCode.OK) return new HttpResponseMessage(Status) { Content = new StringContent("""{"error":{"code":"BAD_REQUEST_ERROR"}}""") };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = $"order_{Guid.NewGuid():N}", amount = body.GetProperty("amount").GetInt64(),
            currency = body.TryGetProperty("currency", out var c) ? c.GetString() : "INR" }) };
    }
}

[Collection(ApiCollection.Name)]
public class RazorpayTests(ApiFactory factory)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {text[..Math.Min(600, text.Length)]}");
        return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement;
    }

    private static string Sign(string order, string payment) => Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(RazorpayStub.Secret), Encoding.UTF8.GetBytes($"{order}|{payment}")));

    [Fact]
    public async Task An_INR_subscription_is_paid_only_with_a_genuine_signature_for_its_own_order()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var (subdomain, email) = ($"rzp-{suffix}", $"owner@rzp-{suffix}.example");
        await Json(await factory.CreateClient().PostAsJsonAsync("/api/v1/public/signup", new
        {
            companyName = $"Razorpay {suffix}", subdomain, countryCode = "IN", baseCurrency = "INR", culture = "en", timeZone = "Asia/Kolkata", adminName = "Owner", adminEmail = email,
            adminPassword = ApiFactory.DemoPassword, planCode = "pro", estimatedEmployees = 10, acceptTerms = true
        }));
        var c = await factory.SignInAsync(subdomain, email);
        async Task<Guid> BuyAsync()
        {
            var r = await Json(await c.PostAsJsonAsync("/api/v1/tenant/subscription/checkout", new { planCode = "pro", cycle = "Monthly", seats = 10, successUrl = "http://localhost/ok", cancelUrl = "http://localhost/no" }));
            Assert.Equal(JsonValueKind.Null, r.GetProperty("checkoutUrl").ValueKind);
            return r.GetProperty("invoiceId").GetGuid();
        }
        async Task<JsonElement> InvoiceAsync(Guid id) => (await Json(await c.GetAsync("/api/v1/tenant/invoices"))).EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == id);
        async Task<string> StatusAsync() => (await Json(await c.GetAsync("/api/v1/tenant/subscription"))).GetProperty("status").GetString()!;
        Task<HttpResponseMessage> OrderAsync(Guid id) => c.PostAsJsonAsync($"/api/v1/tenant/invoices/{id}/razorpay/order", new { });
        Task<HttpResponseMessage> VerifyAsync(Guid id, string? order, string? payment, string? signature) =>
            c.PostAsJsonAsync($"/api/v1/tenant/invoices/{id}/razorpay/verify", new { razorpayOrderId = order, razorpayPaymentId = payment, razorpaySignature = signature });

        // An abandoned purchase is voided by the next one, so its invoice cannot be paid for nothing.
        var abandoned = await BuyAsync();
        var invoice = await BuyAsync();
        Assert.Equal("Void", (await InvoiceAsync(abandoned)).GetProperty("status").GetString());
        Assert.False((await OrderAsync(abandoned)).IsSuccessStatusCode);
        Assert.True((await InvoiceAsync(invoice)).GetProperty("canPayOnline").GetBoolean());

        // Provider trouble: 401 for a refused key, 500 for anything else, and the invoice stays payable.
        try
        {
            RazorpayStub.Status = HttpStatusCode.Unauthorized;
            Assert.Equal(HttpStatusCode.Unauthorized, (await OrderAsync(invoice)).StatusCode);
            RazorpayStub.Status = HttpStatusCode.BadGateway;
            Assert.Equal(HttpStatusCode.InternalServerError, (await OrderAsync(invoice)).StatusCode);
        }
        finally { RazorpayStub.Status = HttpStatusCode.OK; }

        var order = await Json(await OrderAsync(invoice));
        var orderId = order.GetProperty("orderId").GetString()!;
        var paise = (long)((await InvoiceAsync(invoice)).GetProperty("total").GetDecimal() * 100);
        Assert.Equal((paise, "INR", "rzp_test_integration"), (order.GetProperty("amount").GetInt64(), order.GetProperty("currency").GetString(), order.GetProperty("keyId").GetString()));
        Assert.DoesNotContain(RazorpayStub.Secret, order.GetRawText());
        Assert.Equal(paise, RazorpayStub.Requests[^1].GetProperty("amount").GetInt64());
        // Asking again reuses the order: Razorpay takes one payment per order, so nobody pays twice.
        Assert.Equal(orderId, (await Json(await OrderAsync(invoice))).GetProperty("orderId").GetString());

        // Forged, missing, or genuine but for another order: refused, and nothing changes.
        Assert.Equal(HttpStatusCode.BadRequest, (await VerifyAsync(invoice, orderId, "pay_1", Sign(orderId, "pay_2"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await VerifyAsync(invoice, orderId, "pay_1", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await VerifyAsync(invoice, "order_cheap", "pay_1", Sign("order_cheap", "pay_1"))).StatusCode);
        Assert.Equal("Open", (await InvoiceAsync(invoice)).GetProperty("status").GetString());
        Assert.Equal("Trialing", await StatusAsync());

        await Json(await VerifyAsync(invoice, orderId, "pay_1", Sign(orderId, "pay_1")));
        Assert.Equal("Paid", (await InvoiceAsync(invoice)).GetProperty("status").GetString());
        Assert.Equal("Active", await StatusAsync());
        // A repeated callback is harmless.
        await Json(await VerifyAsync(invoice, orderId, "pay_1", Sign(orderId, "pay_1")));

        // An upgrade needs no stored card: the plan changes when the prorated invoice is paid, not before, and the period stays.
        async Task<JsonElement> SubscriptionAsync() => await Json(await c.GetAsync("/api/v1/tenant/subscription"));
        var before = await SubscriptionAsync();
        var upgrade = await Json(await c.PostAsJsonAsync("/api/v1/tenant/subscription/plan", new { planCode = "enterprise", cycle = "Monthly" }));
        Assert.True(upgrade.GetProperty("awaitingPayment").GetBoolean());
        Assert.Equal("pro", (await SubscriptionAsync()).GetProperty("planCode").GetString());
        var upgradeInvoice = upgrade.GetProperty("invoiceId").GetGuid();
        var upgradeOrder = (await Json(await OrderAsync(upgradeInvoice))).GetProperty("orderId").GetString()!;
        await Json(await VerifyAsync(upgradeInvoice, upgradeOrder, "pay_9", Sign(upgradeOrder, "pay_9")));
        var after = await SubscriptionAsync();
        Assert.Equal("enterprise", after.GetProperty("planCode").GetString());
        Assert.Equal(before.GetProperty("currentPeriodEnd").GetDateTime(), after.GetProperty("currentPeriodEnd").GetDateTime());

        // A downgrade is refunded through Razorpay straight away.
        var down = await Json(await c.PostAsJsonAsync("/api/v1/tenant/subscription/plan", new { planCode = "pro", cycle = "Monthly" }));
        Assert.True(down.GetProperty("prorationAmount").GetDecimal() < 0);
        Assert.False(RazorpayStub.Requests[^1].TryGetProperty("receipt", out _));
        Assert.Equal("pro", (await SubscriptionAsync()).GetProperty("planCode").GetString());
    }
}
