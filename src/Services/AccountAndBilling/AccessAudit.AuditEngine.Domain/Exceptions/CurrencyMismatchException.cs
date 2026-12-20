namespace AccessAudit.AccountAndBilling.Domain.Exceptions;

public sealed class CurrencyMismatchException(string left, string right)
    : AccountBillingDomainException("billing.currency_mismatch",
        $"Cannot combine MoneyAmount values with different ISO-4217 currencies ({left}, {right}).");
