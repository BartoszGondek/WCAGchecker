using AccessAudit.AccountAndBilling.Domain.Exceptions;

namespace AccessAudit.AccountAndBilling.Domain.ValueObjects;

public sealed record MoneyAmount
{
    public decimal Value { get; }
    public string Currency { get; }

    public MoneyAmount(decimal value, string? currency)
    {
        var normalized = currency?.Trim().ToUpperInvariant();
        if (value < 0 || normalized is not { Length: 3 } || !normalized.All(char.IsAsciiLetterUpper))
            throw new InvalidCurrencyException(value, currency);
        Value = value;
        Currency = normalized;
    }

    public MoneyAmount Add(MoneyAmount other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Currency != other.Currency) throw new CurrencyMismatchException(Currency, other.Currency);
        return new MoneyAmount(Value + other.Value, Currency);
    }
}
