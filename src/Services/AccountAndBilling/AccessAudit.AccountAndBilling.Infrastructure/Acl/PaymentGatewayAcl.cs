using AccessAudit.AccountAndBilling.Application.Ports;
using AccessAudit.AccountAndBilling.Domain.ValueObjects;

namespace AccessAudit.AccountAndBilling.Infrastructure.Acl;

/// <summary>Facade of the Anti-Corruption Layer: coordinates the translator and the HTTP adapter.</summary>
internal sealed class PaymentGatewayAcl(HttpPaymentGatewayAdapter adapter, PaymentGatewayTranslator translator)
    : IPaymentGatewayPort
{
    public async Task<PaymentAuthorizationResult> AuthorizeSubscriptionChargeAsync(SubscriptionId subscriptionId,
        MoneyAmount amount, PaymentToken paymentToken, Guid idempotencyKey, CancellationToken cancellationToken = default)
    {
        var request = translator.ToGatewayRequest(subscriptionId, amount, paymentToken, idempotencyKey);
        var reply = await adapter.SendChargeAsync(request, cancellationToken);
        if (reply.Success is null)
            throw translator.ToDomainException(reply.Error ?? new(), subscriptionId);
        return translator.ToDomainResult(reply.Success, subscriptionId);
    }

    public async Task<PaymentAuthorizationResult> GetChargeStatusAsync(SubscriptionId subscriptionId,
        Guid idempotencyKey, CancellationToken cancellationToken = default)
    {
        var reply = await adapter.GetChargeAsync(idempotencyKey, cancellationToken);
        if (reply.NotFound) return PaymentAuthorizationResult.NotCharged;
        if (reply.Success is null)
            throw translator.ToDomainException(reply.Error ?? new(), subscriptionId);
        return translator.ToDomainResult(reply.Success, subscriptionId);
    }

    public async Task<PaymentRefundResult> RefundChargeAsync(GatewayTransactionId transactionId, MoneyAmount amount,
        string reason, Guid idempotencyKey, CancellationToken cancellationToken = default)
    {
        var request = translator.ToGatewayRefundRequest(amount, reason, idempotencyKey);
        var reply = await adapter.SendRefundAsync(transactionId.Value, request, cancellationToken);
        return reply.Success is null
            ? throw translator.ToUnavailable(reply.Error ?? new())
            : translator.ToRefundResult(reply.Success);
    }
}
