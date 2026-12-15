using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using HCM.Application.Features.Integration;
using Microsoft.Extensions.Configuration;

namespace HCM.Infrastructure.Integrations;

/// <summary>
/// Signs and posts webhook payloads: header X-HCM-Signature "t={unix},v1={hex(HMAC-SHA256(secret, "{t}.{body}"))}".
/// Refuses private, loopback and link-local destinations (checked on the resolved address at connect time, defeating DNS rebinding),
/// does not follow redirects and times out after 10 seconds.
/// </summary>
public sealed class WebhookSender(IHttpClientFactory factory) : IWebhookSender
{
    public const string ClientName = "webhooks";

    public async Task<WebhookResponse> SendAsync(string url, string secret, string eventType, string deliveryId, string payload, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            return new WebhookResponse(null, false, "Invalid URL.");
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{payload}"))).ToLowerInvariant();
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("X-HCM-Signature", $"t={timestamp},v1={signature}");
        request.Headers.TryAddWithoutValidation("X-HCM-Event", eventType);
        request.Headers.TryAddWithoutValidation("X-HCM-Delivery", deliveryId);
        request.Headers.UserAgent.ParseAdd("WorkIVE-Webhooks/1.0");
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await factory.CreateClient(ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            var code = (int)response.StatusCode;
            return new WebhookResponse(code, response.IsSuccessStatusCode, response.IsSuccessStatusCode ? null : $"HTTP {code}");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new WebhookResponse(null, false, "Timed out after 10 seconds.");
        }
        catch (HttpRequestException ex)
        {
            return new WebhookResponse(null, false, ex.InnerException is BlockedDestinationException blocked ? blocked.Message : "Connection failed: " + ex.Message);
        }
    }

    /// <summary>Primary handler for the webhook HttpClient: resolves the host itself and connects only to public addresses.</summary>
    public static SocketsHttpHandler CreateHandler(IConfiguration configuration)
    {
        var allowPrivate = configuration.GetValue("Webhooks:AllowPrivateNetworks", false);
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(5),
            ConnectCallback = async (context, ct) =>
            {
                var addresses = IPAddress.TryParse(context.DnsEndPoint.Host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
                var target = addresses.FirstOrDefault(a => allowPrivate || IsPublic(a))
                    ?? throw new BlockedDestinationException("Destination resolves to a private or reserved network address.");
                var socket = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(target, context.DnsEndPoint.Port), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
    }

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.Broadcast)) return false;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return !(address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || address.IsIPv6UniqueLocal || address.Equals(IPAddress.IPv6Loopback));
        var b = address.GetAddressBytes();
        return b[0] switch
        {
            0 or 10 or 127 => false,
            100 when b[1] >= 64 && b[1] <= 127 => false,     // carrier-grade NAT
            169 when b[1] == 254 => false,                    // link-local / cloud metadata
            172 when b[1] >= 16 && b[1] <= 31 => false,
            192 when b[1] == 168 => false,
            192 when b[1] == 0 && (b[2] == 0 || b[2] == 2) => false,
            198 when b[1] is 18 or 19 => false,
            >= 224 => false,                                  // multicast and reserved
            _ => true
        };
    }

    [DebuggerDisplay("{Message}")]
    public sealed class BlockedDestinationException(string message) : IOException(message);
}
