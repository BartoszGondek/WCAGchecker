namespace AccessAudit.AccountAndBilling.Domain.ValueObjects;

public sealed record GatewayTransactionId
{
    public string Value { get; }

    public GatewayTransactionId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value.Trim();
    }
}

/// <summary>An authorized charge always carries its transaction reference and processing time.</summary>
public sealed record PaymentAuthorizationResult
{
    public bool IsAuthorized => TransactionId is not null;
    public GatewayTransactionId? TransactionId { get; }
    public DateTimeOffset? ProcessedAtUtc { get; }

    private PaymentAuthorizationResult(GatewayTransactionId? transactionId, DateTimeOffset? processedAtUtc)
        => (TransactionId, ProcessedAtUtc) = (transactionId, processedAtUtc);

    public static PaymentAuthorizationResult Authorized(GatewayTransactionId transactionId, DateTimeOffset processedAtUtc)
        => new(transactionId, processedAtUtc);

    /// <summary>The gateway confirmed that it holds no charge for the given idempotency key.</summary>
    public static PaymentAuthorizationResult NotCharged { get; } = new(null, null);
}

public sealed record PaymentRefundResult(GatewayTransactionId TransactionId, DateTimeOffset ProcessedAtUtc)
{
    public GatewayTransactionId TransactionId { get; } = TransactionId;
    public DateTimeOffset ProcessedAtUtc { get; } = ProcessedAtUtc;
}
