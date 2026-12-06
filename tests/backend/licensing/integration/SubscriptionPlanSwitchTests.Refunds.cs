using System.Net;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class SubscriptionPlanSwitchTests
{
    [Fact]
    public async Task OnlyTheUncreditedPartOfTheOriginalReceiptCanBeRefunded()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, April1);
        var (package, prior) = await BuySingleAndPublishUpgradeAsync(fixture);
        var original = Assert.IsType<Guid>(await fixture.ScalarAsync(
            $"SELECT order_id FROM payment_fulfilments WHERE term_id='{prior:D}'"));
        var confirmation = await RefundRequestTests.ConfirmationIdAsync(package.Payer.Client, package.Account, original);
        fixture.At(April11);
        var quote = await AcceptAsync(package, await RenewalQuoteAsync(package, prior, "Month"));
        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        var report = await MoneyReportingTests.ReadReportAsync(billing, MoneyReportingTests.Window(April1, April11.AddDays(1)));
        var order = Assert.Single(
            MoneyReportingTests.Items(report, "Order"),
            item => item.GetProperty("orderId").GetGuid() == quote.OrderId);
        Assert.Equal("PlanSwitch", order.GetProperty("orderKind").GetString());
        SimulatorPurchaseFixture.AssertStatus(await PayAsync(package, quote), "Verified", "Fulfilled", "Applying");

        await AssertCreditsAreAccountScopedAsync(fixture, package.Account);
        using var excessive = await RefundRequestTests.PostRefundAsync(package.Payer.Client, package.Account,
            RefundRequestTests.RequestBody(original, confirmation, 10001, "Refund unused credit twice"));
        Assert.Equal(HttpStatusCode.BadRequest, excessive.StatusCode);
        Assert.Equal(RefundRequestsV1.AmountInvalid, await CatalogueAdminFixture.CodeAsync(excessive));
        var allowed = await RefundApprovalTests.RequestRefundAsync(package, original, confirmation, 10000);
        var preview = await RefundApprovalTests.PreviewAsync(billing, package.Account, allowed, 10000, "Preserve");
        Assert.Equal(30000, preview.GetProperty("verifiedAmountPaise").GetInt64());
        Assert.Equal(10000, preview.GetProperty("remainingAmountPaise").GetInt64());
    }
}
