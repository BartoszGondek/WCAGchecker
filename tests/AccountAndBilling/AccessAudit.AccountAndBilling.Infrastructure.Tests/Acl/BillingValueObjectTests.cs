using AccessAudit.AccountAndBilling.Domain.Exceptions;
using AccessAudit.AccountAndBilling.Domain.ValueObjects;

namespace AccessAudit.AccountAndBilling.Infrastructure.Tests.Acl;

public class BillingValueObjectTests
{
    [Theory]
    [InlineData("4242424242424242")]
    [InlineData("4242 4242 4242 4242")]
    [InlineData("4242-4242-4242-4242")]
    [InlineData(" ")]
    public void PaymentToken_WhenRawCardNumberOrEmpty_IsRejectedWithoutLeakingIt(string value)
    {
        var error = Assert.Throws<InvalidPaymentTokenException>(() => new PaymentToken(value));
        Assert.DoesNotContain("4242", error.ToString());
    }

    [Theory]
    [InlineData(-1, "PLN")]
    [InlineData(1, "PL")]
    [InlineData(1, null)]
    public void MoneyAmount_WhenInvalid_Throws(int value, string? currency)
        => Assert.Throws<InvalidCurrencyException>(() => new MoneyAmount(value, currency));

    [Fact]
    public void MoneyAmount_Add_SumsSameCurrencyAndRejectsMixed()
    {
        var pln = new MoneyAmount(10.50m, "PLN");
        Assert.Equal(new MoneyAmount(11m, "PLN"), pln.Add(new MoneyAmount(0.50m, "pln")));
        Assert.Throws<CurrencyMismatchException>(() => pln.Add(new MoneyAmount(1m, "EUR")));
        Assert.Equal(10.50m, pln.Value);
    }
}
