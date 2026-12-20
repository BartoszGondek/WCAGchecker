namespace AccessAudit.AuditAndCompliance.Application.Idempotency;

public sealed class IdempotencyInProgressException() : Exception(
    "A request with this Idempotency-Key is currently being processed; retry after the indicated interval.");

public sealed class IdempotencyPayloadMismatchException() : Exception(
    "The Idempotency-Key was already used with a different request payload hash.");
