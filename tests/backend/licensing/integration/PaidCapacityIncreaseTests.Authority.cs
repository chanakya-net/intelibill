using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class PaidCapacityIncreaseTests
{
    [Fact]
    public async Task SuspensionAfterCheckoutPreservesCapturedPaymentAndRestrictedShop()
    {
        await using var fixture = await StartAsync(database, January31);
        var (package, term, path, request) = await PreviewAsync(fixture);
        using var converted = await package.Payer.Client.PostAsJsonAsync(path, request);
        converted.EnsureSuccessStatusCode();
        var order = await AcceptAsync(package, (await converted.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!);
        var attempt = await StartPaymentAsync(package, order);
        using var security = await ReviewedShopReopeningTests.SignInAsync(fixture.Checkout.Delivery, "security-administrator");
        await RestrictionReleaseTests.SuspendAsync(security, $"/api/admin/accounts/{package.Account:D}/restrictions",
            "Shop", package.Shops[1].ShopId, "Trading");
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, order, attempt);
        var paid = await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, order, attempt);
        SimulatorPurchaseFixture.AssertStatus(paid, "Verified", "NeedsReview", "NotApplicable");
        Assert.False(paid.GetProperty("canStart").GetBoolean());
        Assert.Equal(1L, await fixture.CountAsync("payment_confirmations", $"order_id='{order.OrderId}'"));
        Assert.Equal(0L, await fixture.CountAsync("capacity_increases", $"order_id='{order.OrderId}'"));
        Assert.Equal(1L, await fixture.CountAsync("active_operational_restrictions", $"shop_id='{package.Shops[1].ShopId}'"));
        Assert.Equal(February29, (await AccountTermAsync(package, term)).GetProperty("paidThrough").GetDateTimeOffset());
    }

    [Fact]
    public async Task MemberOnlyIncreaseSupersedesAnOlderAcceptedRenewal()
    {
        await using var fixture = await StartAsync(database, January31);
        var package = await fixture.PackageAsync(2, ShopNames);
        var (_, term) = await PurchaseAsync(package, "Month");
        fixture.At(February14);
        var earlier = await AcceptAsync(package, await RenewalQuoteAsync(package, term, "Month"));
        var increase = await IncreaseSeatsAsync(fixture, package, term, February29, capacity: 3);
        var delivery = fixture.Checkout.Delivery;
        await delivery.ScanAsync(true);
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        await PayAsync(package, increase);
        for (var round = 0; round < 2; round++)
        {
            await delivery.DrainAsync(true);
            await delivery.DrainAsync(false);
        }
        var applied = await AccountTermAsync(package, term);
        Assert.Equal(3, applied.GetProperty("purchasedCapacity").GetInt32());
        Assert.Equal(6, applied.GetProperty("memberAllowance").GetInt32());
        Assert.Equal(February29, applied.GetProperty("paidThrough").GetDateTimeOffset());
        using var stale = await package.Payer.Client.PostAsJsonAsync(
            SimulatorPurchaseFixture.AttemptsPath(earlier),
            SimulatorPurchaseFixture.Start(earlier));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("Billing.CheckoutSourceChanged", await CatalogueAdminFixture.CodeAsync(stale));
    }

    [Fact]
    public async Task PrivateIncreaseOnlyChangesTheCreatingOwnersObservation()
    {
        await using var fixture = await StartAsync(database, January31);
        var (package, _, path, request) = await PreviewAsync(fixture);
        var creator = package.Payer.UserId;
        var successor = package.Shops[1].UserId;
        Task Swap(Guid from, Guid to) => CoverageTransferConsentTests.SwapBillingOwnerAsync(fixture, package.Account, from, to);
        Task<string?> Stamp(Guid actor) => AccountStampAsync(fixture, package.Account, actor);
        await Swap(creator, successor);
        var successorBefore = await Stamp(successor);
        await Swap(successor, creator);
        var ownerBefore = await Stamp(creator);
        var managerBefore = await Stamp(successor);
        using var created = await package.Payer.Client.PostAsJsonAsync(path, request);
        created.EnsureSuccessStatusCode();
        Assert.NotEqual(ownerBefore, await Stamp(creator));
        Assert.Equal(managerBefore, await Stamp(successor));
        await Swap(creator, successor);
        Assert.Equal(successorBefore, await Stamp(successor));
    }

    private static async Task<string?> AccountStampAsync(SubscriptionRenewalFixture fixture, Guid account, Guid actor)
    {
        var issuer = fixture.Hosts.Fixture;
        var path = BillingChangeStampsV1.Path(account);
        var assertion = BillingAccountsFixture.Sign(issuer, actor, BillingChangeStampsV1.AccountAction, [], claims =>
        {
            claims["exp"] = issuer.Clock.Now.ToUnixTimeSeconds() + BillingChangeStampsV1.LifetimeSeconds;
            claims["account_id"] = account;
            claims["path"] = path;
        });
        using var client = fixture.Hosts.Licensing.CreateClient();
        using var response = await BillingAccountsFixture.SendAsync(client, assertion, path: path);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<BillingChangeStampsV1>())!.Account;
    }

    [Fact]
    public async Task ManagerAndUnrelatedOwnerCannotReplayOrStartAnIncrease()
    {
        await using var fixture = await StartAsync(database, January31);
        var (package, _, path, request) = await PreviewAsync(fixture);
        using var created = await package.Payer.Client.PostAsJsonAsync(path, request);
        created.EnsureSuccessStatusCode();
        var order = await AcceptAsync(package, (await created.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!);
        var manager = package.Shops[1];
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO billing_account_members(id,account_id,merchant_user_id,role,status,revision,created_at)
            VALUES(gen_random_uuid(),'{package.Account}','{manager.UserId}',2,1,1,now())
            """);
        var foreign = await AccessStatusFixture.SignInAsync(fixture.Hosts, Intelibill.Domain.Enums.ShopRole.Owner);
        foreach (var caller in new[] { manager, foreign })
        {
            using var conversion = await caller.Client.PostAsJsonAsync(path, request);
            Assert.Contains(conversion.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
            using var start = await caller.Client.PostAsJsonAsync(
                SimulatorPurchaseFixture.AttemptsPath(order),
                SimulatorPurchaseFixture.Start(order));
            Assert.Equal(HttpStatusCode.Forbidden, start.StatusCode);
        }
        Assert.Equal(0L, await fixture.CountAsync("payment_attempts", $"order_id='{order.OrderId}'"));
    }

    [Fact]
    public async Task VerifiedManualReceiptAndLateSimulatorCaptureHaveOneCapacityDecision()
    {
        await using var fixture = await StartAsync(database, January31, ManualPaymentTests.Settings);
        var (package, term, path, request) = await PreviewAsync(fixture);
        using var converted = await package.Payer.Client.PostAsJsonAsync(path, request);
        converted.EnsureSuccessStatusCode();
        var order = await AcceptAsync(package, (await converted.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!);
        var attempt = await StartPaymentAsync(package, order);
        var delivery = fixture.Checkout.Delivery;
        await delivery.ScanAsync(true);
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        var manual = ManualPaymentTests.Receipt(order, February14);
        using var receipt = await ComplimentaryGrantFixture.PostAsync(billing, ManualPaymentTests.Path(order), manual);
        Assert.True(receipt.IsSuccessStatusCode, await receipt.Content.ReadAsStringAsync());
        Assert.Equal("Pending", (await receipt.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("fulfilment").GetString());
        using var replay = await ComplimentaryGrantFixture.PostAsync(billing, ManualPaymentTests.Path(order), manual);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, order, attempt);
        await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, order, attempt);
        for (var round = 0; round < 2; round++)
        {
            await delivery.DrainAsync(true);
            await delivery.DrainAsync(false);
        }
        Assert.Equal(
            1L,
            await fixture.CountAsync("capacity_increases", $"order_id='{order.OrderId}' AND receipt_id IS NOT NULL AND state='Applied'"));
        Assert.Equal(1L, await fixture.CountAsync("unmatched_payments", $"order_id='{order.OrderId}' AND classification='DuplicateFunds'"));
        Assert.Equal(2L, await fixture.CountAsync("payment_confirmations", $"order_id='{order.OrderId}'"));
        Assert.Equal(February29, (await AccountTermAsync(package, term)).GetProperty("paidThrough").GetDateTimeOffset());
    }
}
