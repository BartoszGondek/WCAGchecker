using System.Globalization;
using System.Text.Json;
using AccessAudit.AccountAndBilling.Application.Ports;
using AccessAudit.AccountAndBilling.Domain.Exceptions;
using AccessAudit.AccountAndBilling.Domain.ValueObjects;
using AccessAudit.AccountAndBilling.Infrastructure.Acl;
using AccessAudit.AccountAndBilling.Infrastructure.Acl.ExternalContracts;

namespace AccessAudit.AccountAndBilling.Infrastructure.Tests.Acl;

/// <summary>One test per row of the mapping table in docs/architecture/context-map.md, section 3.4.</summary>
public class PaymentGatewayTranslatorTests
{
    private static readonly SubscriptionId Subscription = new(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));
    private static readonly PaymentToken Token = new("tok_visa_accessaudit_4242");
    private static readonly Guid Key = Guid.Parse("c1d2e3f4-1234-4abc-8def-123456789abc");
    private readonly PaymentGatewayTranslator _sut = new();

    [Fact]
    public void ToGatewayRequest_UnderPolishCulture_WritesIntegerCentsAndUppercaseCurrency()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("pl-PL");
        try
        {
            var dto = _sut.ToGatewayRequest(Subscription, new MoneyAmount(199.00m, "pln"), Token, Key);

            using var wire = JsonDocument.Parse(JsonSerializer.Serialize(dto));
            Assert.Equal("19900", wire.RootElement.GetProperty("TX_AMT_CENTS").GetRawText());
            Assert.Equal("PLN", wire.RootElement.GetProperty("TX_CURR").GetString());
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public void ToGatewayRequest_MapsSubscriptionTokenAndIdempotencyKey()
    {
        var dto = _sut.ToGatewayRequest(Subscription, new MoneyAmount(0.01m, "EUR"), Token, Key);

        Assert.Equal("sub_7c9e6679-7425-40de-944b-e07fc1f90ae7", dto.SubscriptionReference);
        Assert.Equal("tok_visa_accessaudit_4242", dto.CardTokenReference);
        Assert.Equal("c1d2e3f4-1234-4abc-8def-123456789abc", dto.IdempotencyKey);
        Assert.Equal(1, dto.AmountInCents);
    }

    [Theory]
    [InlineData("100.005", "PLN")] // A fraction of a cent must not be rounded silently.
    [InlineData("100", "JPY")] // JPY has no cents: multiplying by 100 would overcharge a hundredfold.
    public void ToGatewayRequest_WhenAmountCannotBeExpressedInCents_ThrowsInvalidCurrency(string amount, string currency)
    {
        var money = new MoneyAmount(decimal.Parse(amount, CultureInfo.InvariantCulture), currency);

        var error = Assert.Throws<InvalidCurrencyException>(() => _sut.ToGatewayRequest(Subscription, money, Token, Key));

        Assert.Equal("billing.invalid_currency", error.Code);
        Assert.Equal(currency, error.AttemptedCurrency);
    }

    [Fact]
    public void ToDomainResult_WhenCaptured_MapsTransactionIdAndUtcTime()
    {
        var result = _sut.ToDomainResult(Captured(), Subscription);

        Assert.True(result.IsAuthorized);
        Assert.Equal("pg_tx_20261206_00891", result.TransactionId!.Value);
        Assert.Equal(new DateTimeOffset(2026, 12, 6, 23, 16, 23, TimeSpan.Zero), result.ProcessedAtUtc);
        Assert.Equal(TimeSpan.Zero, result.ProcessedAtUtc!.Value.Offset);
    }

    [Theory]
    [InlineData("CAPTURED", " ")] // Captured without a transaction id is not proof of payment.
    [InlineData("DECLINED", "pg_tx_1")]
    [InlineData("SOMETHING_NEW", "pg_tx_1")]
    public void ToDomainResult_WhenCaptureIsNotProven_ThrowsUnavailable(string status, string transactionId)
        => Assert.Throws<PaymentGatewayUnavailableException>(
            () => _sut.ToDomainResult(Captured(status, transactionId), Subscription));

    [Theory]
    [InlineData("7c9e6679-7425-40de-944b-e07fc1f90ae7")] // Missing prefix.
    [InlineData("sub_not-a-uuid")]
    [InlineData("sub_00000000-0000-0000-0000-000000000001")] // Somebody else's subscription.
    public void ToDomainResult_WhenSubscriptionReferenceIsWrong_ThrowsUnavailable(string reference)
        => Assert.Throws<PaymentGatewayUnavailableException>(
            () => _sut.ToDomainResult(Captured(reference: reference), Subscription));

    [Theory]
    [InlineData("05")]
    [InlineData("51")]
    public void ToDomainException_WhenCardDeclined_ReturnsCardDeclinedException(string gatewayCode)
    {
        var error = Assert.IsType<CardDeclinedException>(
            _sut.ToDomainException(new GatewayErrorDto { ErrorCode = gatewayCode }, Subscription));

        Assert.Equal("billing.card_declined", error.Code);
        Assert.Equal(Subscription.Value, error.SubscriptionId);
        Assert.DoesNotContain(gatewayCode, error.Message); // The foreign code does not leak into the domain.
    }

    [Theory]
    [InlineData("91")]
    [InlineData("77")] // Unknown code: the outcome is uncertain, so it must not look like a decline.
    [InlineData(null)]
    public void ToDomainException_WhenIssuerUnavailableOrUnknown_ReturnsUnavailable(string? gatewayCode)
    {
        var error = Assert.IsType<PaymentGatewayUnavailableException>(
            _sut.ToDomainException(new GatewayErrorDto { ErrorCode = gatewayCode }, Subscription));
        Assert.Equal("billing.payment_gateway_unavailable", error.Code);
    }

    private static GatewayChargeResponseDto Captured(string status = "CAPTURED",
        string transactionId = "pg_tx_20261206_00891", string reference = "sub_7c9e6679-7425-40de-944b-e07fc1f90ae7")
        => new()
        {
            Status = status, TransactionId = transactionId, SubscriptionReference = reference,
            ProcessedEpochSeconds = DateTimeOffset.Parse("2026-12-06T23:16:23Z", CultureInfo.InvariantCulture).ToUnixTimeSeconds()
        };
}
