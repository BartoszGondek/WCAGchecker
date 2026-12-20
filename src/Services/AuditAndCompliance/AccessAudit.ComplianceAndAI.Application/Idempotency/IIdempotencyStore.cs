namespace AccessAudit.AuditAndCompliance.Application.Idempotency;

public sealed record StoredResponse(int StatusCode, string? Location, string Body);

/// <summary>
/// Server-side Idempotency-Key protocol from docs/architecture/rest-and-error-catalog.md, section 2.2.
/// One instance serves one request: Begin, then exactly one of Complete or Abandon.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>Reserves the key. Returns the stored response when this operation has already completed.</summary>
    /// <exception cref="IdempotencyInProgressException">The same request is still being processed.</exception>
    /// <exception cref="IdempotencyPayloadMismatchException">The key was used with a different payload.</exception>
    Task<StoredResponse?> BeginAsync(Guid idempotencyKey, string endpointRoute, string payloadHash,
        CancellationToken cancellationToken = default);

    /// <summary>Commits all pending changes together with the response to replay.</summary>
    Task CompleteAsync(StoredResponse response, CancellationToken cancellationToken = default);

    /// <summary>Discards pending changes and releases the key, so the client may retry with it.</summary>
    Task AbandonAsync(CancellationToken cancellationToken = default);
}
