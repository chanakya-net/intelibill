using System.Net;
using System.Net.Http.Json;
using System.Text;
using Intelibill.Domain.Enums;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class RefundRequestTests
{
    [Fact]
    public async Task WrongAccountNonverifiedAndInvalidAmountsAreRejected()
    {
        await using var fixture = await StartAsync(database, RequestedInstant);
        var package = await fixture.PackageAsync(2, ShopNames);
        var (purchase, term) = await PurchaseAsync(package, "Month");
        var confirmation = await ConfirmationIdAsync(package.Payer.Client, package.Account, purchase.OrderId);

        // Second order on the same account with a started but uncaptured attempt (no payment confirmation).
        var secondQuote = await AcceptAsync(package, await RenewalQuoteAsync(package, term, "Month"));
        var uncapturedAttempt = await StartPaymentAsync(package, secondQuote);

        // Second billing account owned by the same payer, plus an unrelated outsider.
        var otherAccount = await AccessStatusFixture.CreateAccountAsync(package.Payer.Client, "Other Account");
        var stranger = await AccessStatusFixture.SignInAsync(fixture.Hosts, ShopRole.Owner);

        // Wrong account and unverified/mismatched payment references are indistinguishable 404s.
        foreach (var (account, order, confirm) in new[]
        {
            (otherAccount, purchase.OrderId, confirmation),
            (package.Account, secondQuote.OrderId, uncapturedAttempt),
            (package.Account, secondQuote.OrderId, confirmation),
            (package.Account, purchase.OrderId, Guid.NewGuid()),
        })
        {
            using var missing = await PostRefundAsync(package.Payer.Client, account,
                RequestBody(order, confirm, 1000L, "Valid reason for lookup check"));
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.Equal(RefundRequestsV1.PaymentNotFound, await CatalogueAdminFixture.CodeAsync(missing));
        }

        using var forbidden = await PostRefundAsync(stranger.Client, package.Account,
            RequestBody(purchase.OrderId, confirmation, 1000L, "Outsider attempt"));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // Invalid amounts: zero, negative, above verified receipt, above MaxPaise, and fractional JSON.
        foreach (var badAmount in new[] { 0L, -1L, 12001L, CheckoutOrdersV1.MaxPaise + 1 })
        {
            using var bad = await PostRefundAsync(package.Payer.Client, package.Account,
                RequestBody(purchase.OrderId, confirmation, badAmount, "Amount boundary check"));
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Equal(RefundRequestsV1.AmountInvalid, await CatalogueAdminFixture.CodeAsync(bad));
        }

        using var fractionalContent = new StringContent(
            $"{{\"operationKey\":\"{Guid.NewGuid():D}\",\"orderId\":\"{purchase.OrderId:D}\"," +
            $"\"confirmationId\":\"{confirmation:D}\",\"amountPaise\":12.5,\"reason\":\"Fractional check\"}}",
            Encoding.UTF8, "application/json");
        using var fractional = await package.Payer.Client.PostAsync(RefundsPath(package.Account), fractionalContent);
        Assert.Equal(HttpStatusCode.BadRequest, fractional.StatusCode);

        // Invalid reasons and empty identities.
        foreach (var badReason in new[] { "", "   ", new string(
            'x',
            RefundRequestsV1.MaxReasonLength + 1), "line1\nline2", "bad\u0085control" })
        {
            using var bad = await PostRefundAsync(package.Payer.Client, package.Account,
                RequestBody(purchase.OrderId, confirmation, 1000L, badReason));
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Equal(RefundRequestsV1.Invalid, await CatalogueAdminFixture.CodeAsync(bad));
        }

        foreach (var body in new[]
        {
            RequestBody(purchase.OrderId, confirmation, 1000L, "Empty key", Guid.Empty),
            RequestBody(Guid.Empty, confirmation, 1000L, "Empty order"),
            RequestBody(purchase.OrderId, Guid.Empty, 1000L, "Empty confirmation"),
        })
        {
            using var bad = await PostRefundAsync(package.Payer.Client, package.Account, body);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Equal(RefundRequestsV1.Invalid, await CatalogueAdminFixture.CodeAsync(bad));
        }

        Assert.Equal(0L, await fixture.CountAsync("refund_requests"));
    }

    [Fact]
    public async Task ManualVerifiedPaymentConfirmationSupportsRefundRequest()
    {
        var clock = new BillingDelegationClock { Now = SimulatorPurchaseFixture.WholeSecondStart };
        await using var fixture = await SimulatorPurchaseFixture.StartAsync(database, clock, ManualPaymentTests.Settings);
        var purchase = await fixture.AcceptedQuoteAsync(1);
        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture);
        using var receipt = await ComplimentaryGrantFixture.PostAsync(billing, ManualPaymentTests.Path(purchase.Quote),
            ManualPaymentTests.Receipt(purchase.Quote, clock.Now));
        Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);

        var confirmation = await ConfirmationIdAsync(purchase.Payer.Client, purchase.Account, purchase.Quote.OrderId);
        using var response = await PostRefundAsync(purchase.Payer.Client, purchase.Account,
            RequestBody(purchase.Quote.OrderId, confirmation, purchase.Quote.AmountPaise, "Manual receipt refund request"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1L, await fixture.CountAsync("refund_requests", "manual_receipt_id IS NOT NULL AND attempt_id IS NULL"));
    }

    [Fact]
    public async Task CompactUtf8OversizedReasonReturnsBadRequestAndMaxMultilingualReasonPasses()
    {
        await using var fixture = await StartAsync(database, RequestedInstant);
        var package = await fixture.PackageAsync(1, ["Multilingual Shop"]);
        var (purchase, _) = await PurchaseAsync(package, "Month");
        var confirmation = await ConfirmationIdAsync(package.Payer.Client, package.Account, purchase.OrderId);

        var oversizedReason = new string('अ', 700);
        var oversizedJson =
            $"{{\"operationKey\":\"{Guid.NewGuid():D}\",\"orderId\":\"{purchase.OrderId:D}\"," +
            $"\"confirmationId\":\"{confirmation:D}\",\"amountPaise\":1000,\"reason\":\"{oversizedReason}\"}}";
        Assert.True(Encoding.UTF8.GetByteCount(oversizedJson) <= RefundRequestsV1.MaxCreateBytes);
        using var oversizedContent = new StringContent(oversizedJson, Encoding.UTF8, "application/json");
        using var oversized = await package.Payer.Client.PostAsync(RefundsPath(package.Account), oversizedContent);
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);
        Assert.Equal(RefundRequestsV1.Invalid, await CatalogueAdminFixture.CodeAsync(oversized));
        Assert.Equal(0L, await fixture.CountAsync("refund_requests"));

        var maxMultilingual = new string('अ', RefundRequestsV1.MaxReasonLength);
        var validJson =
            $"{{\"operationKey\":\"{Guid.NewGuid():D}\",\"orderId\":\"{purchase.OrderId:D}\"," +
            $"\"confirmationId\":\"{confirmation:D}\",\"amountPaise\":1000,\"reason\":\"{maxMultilingual}\"}}";
        using var validContent = new StringContent(validJson, Encoding.UTF8, "application/json");
        using var valid = await package.Payer.Client.PostAsync(RefundsPath(package.Account), validContent);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.Equal(1L, await fixture.CountAsync("refund_requests"));
    }
}
