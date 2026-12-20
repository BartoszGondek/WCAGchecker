using System.Security.Cryptography;
using System.Text.Json;
using AccessAudit.AuditAndCompliance.Application.Idempotency;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace AccessAudit.AuditAndCompliance.Presentation.Infrastructure;

/// <summary>Runs a POST operation at most once per Idempotency-Key and replays its stored response on retries.</summary>
public sealed class IdempotentRequestExecutor(IIdempotencyStore store, IOptions<JsonOptions> json)
{
    private readonly JsonSerializerOptions _json = json.Value.JsonSerializerOptions;

    public async Task<IActionResult> ExecuteAsync<TRequest, TResponse>(HttpContext context, Guid idempotencyKey,
        TRequest request, int successStatus, Func<Task<TResponse>> operation, Func<TResponse, string?> location,
        CancellationToken cancellationToken)
    {
        var route = $"{context.Request.Method} {context.Request.Path.Value!.ToLowerInvariant()}";
        // Serializing the bound request gives a canonical form: whitespace and property order do not matter.
        var payloadHash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, _json)));

        var response = await store.BeginAsync(idempotencyKey, route, payloadHash, cancellationToken);
        if (response is not null)
        {
            context.Response.Headers["Idempotent-Replayed"] = "true";
            return ToResult(context, response);
        }

        try
        {
            var result = await operation();
            response = new StoredResponse(successStatus, location(result), JsonSerializer.Serialize(result, _json));
            await store.CompleteAsync(response, cancellationToken);
        }
        catch
        {
            // Failures are not terminal outcomes: release the key even when the client has already disconnected.
            await store.AbandonAsync(CancellationToken.None);
            throw;
        }
        return ToResult(context, response);
    }

    private static ContentResult ToResult(HttpContext context, StoredResponse response)
    {
        if (response.Location is not null) context.Response.Headers.Location = response.Location;
        return new ContentResult
        {
            StatusCode = response.StatusCode, Content = response.Body, ContentType = "application/json; charset=utf-8"
        };
    }
}
