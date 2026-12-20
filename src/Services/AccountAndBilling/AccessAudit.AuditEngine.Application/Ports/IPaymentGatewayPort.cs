using AccessAudit.AccountAndBilling.Domain.Exceptions;
using AccessAudit.AccountAndBilling.Domain.ValueObjects;

namespace AccessAudit.AccountAndBilling.Application.Ports;

/// <summary>
/// Domain-facing contract of the Anti-Corruption Layer (docs/architecture/context-map.md, section 3.3).
/// Only domain types are allowed in its signatures.
/// </summary>
public interface IPaymentGatewayPort
{
    /// <exception cref="CardDeclinedException">The card was declined; never retry automatically.</exception>
    /// <exception cref="PaymentGatewayUnavailableException">The outcome is unknown; reconcile with
    /// <see cref="GetChargeStatusAsync"/> using the same idempotency key before retrying.</exception>
    Task<PaymentAuthorizationResult> AuthorizeSubscriptionChargeAsync(
        SubscriptionId subscriptionId,
        MoneyAmount amount,
        PaymentToken paymentToken,
        Guid idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<PaymentAuthorizationResult> GetChargeStatusAsync(
        SubscriptionId subscriptionId,
        Guid idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<PaymentRefundResult> RefundChargeAsync(
        GatewayTransactionId transactionId,
        MoneyAmount amount,
        string reason,
        Guid idempotencyKey,
        CancellationToken cancellationToken = default);
}
