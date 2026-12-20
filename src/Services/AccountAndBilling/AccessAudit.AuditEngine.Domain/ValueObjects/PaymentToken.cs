using AccessAudit.AccountAndBilling.Domain.Exceptions;

namespace AccessAudit.AccountAndBilling.Domain.ValueObjects;

/// <summary>Opaque card token issued by the gateway. A raw card number (PAN) is never accepted.</summary>
public sealed record PaymentToken
{
    public string Value { get; }

    public PaymentToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || LooksLikeCardNumber(value)) throw new InvalidPaymentTokenException();
        Value = value.Trim();
    }

    // The token may still be a secret, so it must not leak through logs or exception messages.
    public override string ToString() => "PaymentToken(***)";

    private static bool LooksLikeCardNumber(string value)
    {
        var compact = value.Where(c => c is not (' ' or '-')).ToArray();
        return compact.Length is >= 13 and <= 19 && compact.All(char.IsAsciiDigit);
    }
}
