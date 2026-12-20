namespace AccessAudit.AuditAndCompliance.Infrastructure.Persistence;

/// <summary>Row of auditandcompliance.IdempotentRequests (rest-and-error-catalog.md, section 2.3).</summary>
internal sealed class IdempotentRequest
{
    public const string InProgress = "InProgress";
    public const string Completed = "Completed";

    public required Guid IdempotencyKey { get; init; }
    public required string EndpointRoute { get; init; }
    public required string RequestPayloadHash { get; init; }
    public string Status { get; set; } = InProgress;
    public int? ResponseStatusCode { get; set; }
    public string? ResponseContentType { get; set; }
    public string? ResponseLocation { get; set; }
    public string? ResponseBody { get; set; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public required DateTimeOffset ExpiresAtUtc { get; init; }
}
