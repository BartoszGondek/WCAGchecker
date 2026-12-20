namespace AccessAudit.AccountAndBilling.Domain.Exceptions;

// The rejected value is deliberately not exposed: it may be a raw card number.
public sealed class InvalidPaymentTokenException()
    : AccountBillingDomainException("billing.invalid_payment_token",
        "A payment requires an opaque gateway token; raw card numbers are not accepted.");
