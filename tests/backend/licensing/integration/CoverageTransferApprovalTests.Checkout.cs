using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.CoverageTransferConsentTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CoverageTransferApprovalTests
{
    [Fact]
    public async Task ReceivingOwnerCanPurchaseTheNamedShopOnlyAfterItsCarriedPeriodEnds()
    {
        using var rsa = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var s = await StartAsync(database, rsa);
        var id = await ConsentedAsync(s, s.Permit.ValidUntil);
        var (manager, _) = await s.F.Checkout.Trial.Catalogue.ManagerAsync("checkout@example.test");
        using var session = manager;
        var merchantIdentityClock = s.F.Hosts.Fixture.Clock.Now;
        var key = await ApproveAsync(s, id, manager);
        await DrainAsync(s);
        await AdvanceAsync(s, s.Permit.ValidUntil);
        await AssertStateAsync(manager, AdminPath(s, id), key, "Applied");

        var named = s.Destination with { Shops = [s.North] };
        s.F.Hosts.Fixture.Clock.Now = merchantIdentityClock;
        using var switchSource = await SubscriptionRenewalFixture.TryRenewalQuoteAsync(s.Source, s.Term, "Year");
        Assert.Equal(HttpStatusCode.BadRequest, switchSource.StatusCode);
        Assert.Equal(CheckoutOrdersV1.Invalid, await CodeAsync(switchSource));
        var path = CheckoutQuoteTests.OrdersPath(named.Account);
        var quote = new CreateCheckoutQuoteV1(Guid.NewGuid(), named.Plan, "Month", [s.North.ShopId], 0, 1);
        using var overlap = await named.Payer.Client.PostAsJsonAsync(path, quote);
        Assert.Equal(HttpStatusCode.BadRequest, overlap.StatusCode);
        Assert.Equal(CheckoutOrdersV1.Invalid, await CodeAsync(overlap));

        s.F.At(CapacityIncreaseQuoteTests.February29);
        var (_, term) = await SubscriptionRenewalFixture.PurchaseAsync(named, "Month");
        await AdvanceAsync(s, CapacityIncreaseQuoteTests.February29);
        Assert.NotEqual(s.DestinationTerm, term);
        Assert.Equal(term, await s.F.Checkout.Delivery.MerchantScalarAsync(
            $"SELECT term_id FROM shop_license_states WHERE account_id='{named.Account}' AND shop_id='{s.North.ShopId}'"));
        Assert.Equal(
            "Allowed",
            await CoverageExceptionTests.FencedTradingAtAsync(s.F, s.North.ShopId, CapacityIncreaseQuoteTests.February29));
        Assert.Equal(1L, await s.F.CountAsync("payment_fulfilment_shops",
            $"account_id='{named.Account}' AND shop_id='{s.North.ShopId}' AND term_id='{term}'"));
        Assert.Equal(3L, await s.F.CountAsync("payment_fulfilment_shops", $"term_id='{s.Term}'"));
    }
}
