using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AccessAudit.AccountAndBilling.Application.Ports;
using AccessAudit.AccountAndBilling.Infrastructure.Acl.ExternalContracts;

namespace AccessAudit.AccountAndBilling.Infrastructure.Acl;

/// <summary>Exactly one side is set: a success body, or a business error body (HTTP 402 / 404).</summary>
internal sealed record GatewayReply(GatewayChargeResponseDto? Success, GatewayErrorDto? Error, bool NotFound = false);

/// <summary>Network I/O only. Every transport failure becomes <see cref="PaymentGatewayUnavailableException"/>.</summary>
internal sealed class HttpPaymentGatewayAdapter(HttpClient http)
{
    public Task<GatewayReply> SendChargeAsync(GatewayChargeRequestDto request, CancellationToken cancellationToken)
        => SendAsync(HttpMethod.Post, "gateway/v2/charges", JsonContent.Create(request), cancellationToken);

    public Task<GatewayReply> GetChargeAsync(Guid idempotencyKey, CancellationToken cancellationToken)
        => SendAsync(HttpMethod.Get, $"gateway/v2/charges/by-idempotency-key/{idempotencyKey:D}", null, cancellationToken);

    public Task<GatewayReply> SendRefundAsync(string transactionId, GatewayRefundRequestDto request,
        CancellationToken cancellationToken)
        => SendAsync(HttpMethod.Post, $"gateway/v2/charges/{Uri.EscapeDataString(transactionId)}/refunds",
            JsonContent.Create(request), cancellationToken);

    private async Task<GatewayReply> SendAsync(HttpMethod method, string path, HttpContent? content,
        CancellationToken cancellationToken)
    {
        try
        {
            using var message = new HttpRequestMessage(method, path) { Content = content };
            using var response = await http.SendAsync(message, cancellationToken);

            if (response.IsSuccessStatusCode)
                return new GatewayReply(await ReadAsync<GatewayChargeResponseDto>(response, cancellationToken), null);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new GatewayReply(null, null, NotFound: true);
            if (response.StatusCode == HttpStatusCode.PaymentRequired)
                return new GatewayReply(null, await ReadAsync<GatewayErrorDto>(response, cancellationToken));

            throw new PaymentGatewayUnavailableException($"The payment gateway answered with HTTP {(int)response.StatusCode}.");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            throw new PaymentGatewayUnavailableException("The payment gateway could not be reached or sent an unreadable reply.", e);
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient.Timeout elapsed; cancellation requested by our own caller is propagated unchanged.
            throw new PaymentGatewayUnavailableException("The payment gateway timed out.", e);
        }
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
        => await response.Content.ReadFromJsonAsync<T>(cancellationToken) ?? throw new JsonException("Empty gateway reply.");
}
