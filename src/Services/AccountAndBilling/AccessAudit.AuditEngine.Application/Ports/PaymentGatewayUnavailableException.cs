namespace AccessAudit.AccountAndBilling.Application.Ports;

/// <summary>Technical integration failure: the gateway outcome is unknown. Not a business rule violation.</summary>
public sealed class PaymentGatewayUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code => "billing.payment_gateway_unavailable";
}
