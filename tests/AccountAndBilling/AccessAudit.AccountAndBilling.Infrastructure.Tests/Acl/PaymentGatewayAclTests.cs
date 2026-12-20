using System.Net;
using System.Text;
using AccessAudit.AccountAndBilling.Application.Ports;
using AccessAudit.AccountAndBilling.Domain.Aggregates;
using AccessAudit.AccountAndBilling.Domain.Exceptions;
using AccessAudit.AccountAndBilling.Domain.ValueObjects;
using AccessAudit.AccountAndBilling.Infrastructure.Acl;

namespace AccessAudit.AccountAndBilling.Infrastructure.Tests.Acl;

/// <summary>Real facade, adapter and translator; only the network transport is replaced.</summary>
public class PaymentGatewayAclTests
{
    private static readonly MoneyAmount Price = new(199.00m, "PLN");
    private static readonly PaymentToken Token = new("tok_visa_accessaudit_4242");
    private readonly Subscription _subscription = new(Guid.NewGuid());

    [Fact]
    public async Task Authorize_WhenCaptured_SendsForeignContractAndReturnsDomainResult()
    {
        var gateway = new FakeTransport(HttpStatusCode.OK, Captured());

        var result = await Charge(gateway);

        Assert.True(result.IsAuthorized);
        Assert.Equal("pg_tx_1", result.TransactionId!.Value);
        Assert.Equal("POST https://gateway.test/gateway/v2/charges", gateway.Request);
        Assert.Contains("\"TX_AMT_CENTS\":19900", gateway.Body);
    }

    [Fact]
    public async Task Authorize_WhenCardDeclined_ThrowsAndSubscriptionStaysInactive()
    {
        var gateway = new FakeTransport(HttpStatusCode.PaymentRequired, """{"PG_ERR_CODE":"05","PG_ERR_MSG":"CARD_DECLINED"}""");

        await Assert.ThrowsAsync<CardDeclinedException>(() => Charge(gateway));

        Assert.False(_subscription.IsActive);
        Assert.Equal(1, gateway.Calls); // A decline is never retried automatically.
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, """{"PG_ERR_CODE":"91"}""")]
    [InlineData(HttpStatusCode.OK, "<html>proxy error</html>")]
    public async Task Authorize_WhenReplyIsUnusable_ThrowsUnavailable(HttpStatusCode status, string body)
        => await Assert.ThrowsAsync<PaymentGatewayUnavailableException>(() => Charge(new FakeTransport(status, body)));

    [Fact]
    public async Task Authorize_WhenGatewayTimesOut_ThrowsUnavailable()
        => await Assert.ThrowsAsync<PaymentGatewayUnavailableException>(
            () => Charge(new FakeTransport(new TaskCanceledException("timeout"))));

    [Fact]
    public async Task Authorize_WhenCallerCancels_PropagatesCancellation()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Charge(new FakeTransport(new TaskCanceledException()), cancelled.Token));
    }

    [Fact]
    public async Task GetChargeStatus_WhenGatewayHasNoCharge_ReportsNotCharged()
    {
        var result = await Acl(new FakeTransport(HttpStatusCode.NotFound, ""))
            .GetChargeStatusAsync(_subscription.Identity, Guid.NewGuid());
        Assert.False(result.IsAuthorized);
    }

    [Fact]
    public async Task Refund_WhenRefunded_ReturnsDomainResult()
    {
        var gateway = new FakeTransport(HttpStatusCode.OK, """{"TX_ID":"pg_tx_1","PG_STATUS":"REFUNDED","TX_PROCESSED_EPOCH":1796591783}""");
        var result = await Acl(gateway).RefundChargeAsync(new GatewayTransactionId("pg_tx_1"), Price, "requested", Guid.NewGuid());
        Assert.Equal("pg_tx_1", result.TransactionId.Value);
        Assert.Equal("POST https://gateway.test/gateway/v2/charges/pg_tx_1/refunds", gateway.Request);
    }

    private Task<PaymentAuthorizationResult> Charge(FakeTransport gateway, CancellationToken cancellationToken = default)
        => Acl(gateway).AuthorizeSubscriptionChargeAsync(_subscription.Identity, Price, Token, Guid.NewGuid(), cancellationToken);

    private static IPaymentGatewayPort Acl(FakeTransport gateway) => new PaymentGatewayAcl(
        new HttpPaymentGatewayAdapter(new HttpClient(gateway) { BaseAddress = new Uri("https://gateway.test/") }),
        new PaymentGatewayTranslator());

    private string Captured() =>
        $$"""{"TX_ID":"pg_tx_1","PG_STATUS":"CAPTURED","TX_PROCESSED_EPOCH":1796591783,"SUB_EXT_REF":"sub_{{_subscription.Id}}"}""";

    private sealed class FakeTransport : HttpMessageHandler
    {
        private readonly Exception? _failure;
        private readonly HttpStatusCode _status;
        private readonly string _body = "";

        public FakeTransport(HttpStatusCode status, string body) => (_status, _body) = (status, body);
        public FakeTransport(Exception failure) => _failure = failure;

        public int Calls { get; private set; }
        public string? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            if (_failure is not null) throw _failure;
            Request = $"{request.Method} {request.RequestUri}";
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(_status) { Content = new StringContent(_body, Encoding.UTF8, "application/json") };
        }
    }
}
