using System.Globalization;
using AccessAudit.AccountAndBilling.Application.Ports;
using AccessAudit.AccountAndBilling.Domain.Exceptions;
using AccessAudit.AccountAndBilling.Domain.ValueObjects;
using AccessAudit.AccountAndBilling.Infrastructure.Acl.ExternalContracts;

namespace AccessAudit.AccountAndBilling.Infrastructure.Acl;

/// <summary>Pure translation between the gateway's wire model and our domain. No network I/O.</summary>
internal sealed class PaymentGatewayTranslator
{
    private const string SubscriptionPrefix = "sub_";
    private const string CapturedStatus = "CAPTURED";
    private const string RefundedStatus = "REFUNDED";

    // Only currencies with exactly two minor-unit digits: cents = amount * 100 is wrong for JPY or KWD.
    private static readonly HashSet<string> SupportedCurrencies = ["PLN", "EUR", "USD", "GBP"];

    public GatewayChargeRequestDto ToGatewayRequest(SubscriptionId subscriptionId, MoneyAmount amount,
        PaymentToken paymentToken, Guid idempotencyKey)
        => new()
        {
            SubscriptionReference = SubscriptionPrefix + subscriptionId.Value.ToString("D", CultureInfo.InvariantCulture),
            AmountInCents = ToCents(amount),
            Currency = amount.Currency,
            CardTokenReference = paymentToken.Value,
            IdempotencyKey = idempotencyKey.ToString("D", CultureInfo.InvariantCulture)
        };

    public GatewayRefundRequestDto ToGatewayRefundRequest(MoneyAmount amount, string reason, Guid idempotencyKey)
        => new()
        {
            AmountInCents = ToCents(amount),
            Currency = amount.Currency,
            Reason = reason,
            IdempotencyKey = idempotencyKey.ToString("D", CultureInfo.InvariantCulture)
        };

    public PaymentAuthorizationResult ToDomainResult(GatewayChargeResponseDto response, SubscriptionId expectedSubscription)
    {
        if (ToSubscriptionId(response.SubscriptionReference) != expectedSubscription)
            throw new PaymentGatewayUnavailableException("The gateway answered for a different subscription.");
        return PaymentAuthorizationResult.Authorized(
            ToTransactionId(response, CapturedStatus), ToUtc(response.ProcessedEpochSeconds));
    }

    public PaymentRefundResult ToRefundResult(GatewayChargeResponseDto response)
        => new(ToTransactionId(response, RefundedStatus), ToUtc(response.ProcessedEpochSeconds));

    public Exception ToDomainException(GatewayErrorDto error, SubscriptionId subscriptionId) => error.ErrorCode switch
    {
        "05" or "51" => new CardDeclinedException(subscriptionId.Value),
        _ => ToUnavailable(error)
    };

    public PaymentGatewayUnavailableException ToUnavailable(GatewayErrorDto error)
        => new($"The payment gateway did not confirm the operation (PG_ERR_CODE={error.ErrorCode ?? "none"}).");

    private static long ToCents(MoneyAmount amount)
    {
        if (!SupportedCurrencies.Contains(amount.Currency)) throw new InvalidCurrencyException(amount.Value, amount.Currency);
        var cents = amount.Value * 100m;
        if (cents != decimal.Truncate(cents) || cents > long.MaxValue)
            throw new InvalidCurrencyException(amount.Value, amount.Currency);
        return (long)cents;
    }

    private static SubscriptionId ToSubscriptionId(string? reference)
        => reference is not null
           && reference.StartsWith(SubscriptionPrefix, StringComparison.Ordinal)
           && Guid.TryParseExact(reference[SubscriptionPrefix.Length..], "D", out var id)
            ? new SubscriptionId(id)
            : throw new PaymentGatewayUnavailableException("The gateway returned a malformed subscription reference.");

    private static GatewayTransactionId ToTransactionId(GatewayChargeResponseDto response, string expectedStatus)
        => response.Status == expectedStatus && !string.IsNullOrWhiteSpace(response.TransactionId)
            ? new GatewayTransactionId(response.TransactionId)
            : throw new PaymentGatewayUnavailableException(
                $"The gateway did not prove the {expectedStatus} status with a transaction identifier.");

    private static DateTimeOffset ToUtc(long epochSeconds) => DateTimeOffset.FromUnixTimeSeconds(epochSeconds);
}
