using System.Text.Json.Serialization;

namespace AccessAudit.AccountAndBilling.Infrastructure.Acl.ExternalContracts;

// Foreign wire contract of the payment gateway. These types must never leave Infrastructure.Acl (FF-04).

internal sealed class GatewayChargeRequestDto
{
    [JsonPropertyName("SUB_EXT_REF")] public required string SubscriptionReference { get; init; }
    [JsonPropertyName("TX_AMT_CENTS")] public required long AmountInCents { get; init; }
    [JsonPropertyName("TX_CURR")] public required string Currency { get; init; }
    [JsonPropertyName("CARD_TOK_REF")] public required string CardTokenReference { get; init; }
    [JsonPropertyName("IDEM_KEY")] public required string IdempotencyKey { get; init; }
}

internal sealed class GatewayRefundRequestDto
{
    [JsonPropertyName("TX_AMT_CENTS")] public required long AmountInCents { get; init; }
    [JsonPropertyName("TX_CURR")] public required string Currency { get; init; }
    [JsonPropertyName("REASON")] public required string Reason { get; init; }
    [JsonPropertyName("IDEM_KEY")] public required string IdempotencyKey { get; init; }
}

internal sealed class GatewayChargeResponseDto
{
    [JsonPropertyName("TX_ID")] public string? TransactionId { get; init; }
    [JsonPropertyName("PG_STATUS")] public string? Status { get; init; }
    [JsonPropertyName("TX_PROCESSED_EPOCH")] public long ProcessedEpochSeconds { get; init; }
    [JsonPropertyName("SUB_EXT_REF")] public string? SubscriptionReference { get; init; }
}

internal sealed class GatewayErrorDto
{
    [JsonPropertyName("PG_ERR_CODE")] public string? ErrorCode { get; init; }
    [JsonPropertyName("PG_ERR_MSG")] public string? Message { get; init; }
}
