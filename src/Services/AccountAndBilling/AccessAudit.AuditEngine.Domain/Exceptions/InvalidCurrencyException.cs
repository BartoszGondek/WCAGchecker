namespace AccessAudit.AccountAndBilling.Domain.Exceptions;

public sealed class InvalidCurrencyException(decimal attemptedAmount, string? attemptedCurrency)
    : AccountBillingDomainException("billing.invalid_currency",
        "Amount must be >= 0 with a supported precision and currency must be a supported 3-letter ISO-4217 code.")
{
    public decimal AttemptedAmount { get; } = attemptedAmount;
    public string? AttemptedCurrency { get; } = attemptedCurrency;
}
