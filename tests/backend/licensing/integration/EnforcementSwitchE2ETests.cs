using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Delivery;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;
using static Intelibill.Licensing.Integration.Tests.EnforcementAcceptanceTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class EnforcementSwitchE2ETests(LicensingPostgreSqlFixture database)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    private static readonly IReadOnlyDictionary<string, string?> EnforcementOnSettings =
        new Dictionary<string, string?> { ["Licensing:EnforcementEnabled"] = "true" };

    [Fact]
    public async Task UnprojectedNewShopBlocksTradingWhileKeepingSetupBillingTrialAndPurchaseReachable()
    {
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(
            database, businessClock: clock, merchantExtras: EnforcementOnSettings, merchantServices: _ => { });
        var owner = await CreateTradingShopAsync(fixture.Hosts);
        using var client = owner.Client;
        Assert.Equal(0L, await fixture.MerchantScalarAsync(
            $"SELECT count(*) FROM shop_license_states WHERE shop_id = '{owner.ShopId:D}'"));

        await AssertUnprojectedActionsBlockedAsync(fixture, owner);

        using var setup = await client.PutAsJsonAsync($"/api/shops/{owner.ShopId:D}/tax-profile", new
        {
            taxRegime = "Unregistered",
            stateCode = "29",
            legalName = "Setup Ready Store",
            invoiceSeriesCode = "A",
            eInvoiceStatus = "BelowThreshold",
        });
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);

        var status = await AccessStatusFixture.ReadAsync(await ShopStatusAsync(client, owner.ShopId));
        Assert.False(status.GetProperty("observeOnly").GetBoolean());
        Assert.Equal("PendingActivation", status.GetProperty("state").GetString());

        var account = await CreateAccountAsync(client);
        using var plans = await client.GetAsync("/api/billing/plans");
        Assert.Equal(HttpStatusCode.OK, plans.StatusCode);
        await EntitlementDeliveryFixture.LinkAsync(account, owner, owner);

        var plan = await CheckoutQuoteTests.PublishPlanAsync(fixture.Trial);
        var quoteNow = BillingAccountsFixture.WholeSecondNow().AddMinutes(1);
        clock.Now = quoteNow;
        fixture.Hosts.Fixture.Clock.Now = quoteNow;
        fixture.Transport.LeaseClock.Now = quoteNow.AddMinutes(1);
        var quote = await CheckoutQuoteTests.CreateQuoteAsync(client, account,
            new CreateCheckoutQuoteV1(Guid.NewGuid(), plan, "Month", [owner.ShopId], 0, 1));
        Assert.Equal(account, quote.AccountId);

        var trial = await ShopTrialTests.StartAndWaitAsync(owner, fixture.Trial.Accept());
        Assert.Equal("Applied", trial.Status);
        await DrainAsync(fixture);
        Assert.NotNull(await ReadActivationAsync(fixture, owner.ShopId));

        var (serviceId, _) = await AddServiceAsync(owner);
        using var sale = await client.PostAsJsonAsync("/api/sales", SaleRequest(serviceId, "switch-on-after-trial"));
        Assert.Equal(HttpStatusCode.Created, sale.StatusCode);
    }

    [Fact]
    public async Task NewShopProjectionEnforcesFullMatrixAndReportsEnforcedAcrossMerchantAndProvider()
    {
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(
            database, businessClock: clock, merchantExtras: EnforcementOnSettings, merchantServices: _ => { });
        var owner = await CreateTradingShopAsync(fixture.Hosts);
        using var client = owner.Client;
        var account = await CreateAccountAsync(client);
        var manager = fixture.Trial.CatalogueManager!;
        await EntitlementDeliveryFixture.LinkAsync(account, owner, owner);
        await ComplimentaryGrantFixture.GrantAsync(
            manager, account, ComplimentaryGrantFixture.Draft([owner.ShopId], clock.Now, clock.Now.AddDays(5), memberAllowance: 1));
        await DrainAsync(fixture);

        var activatedAt = await ReadActivationAsync(fixture, owner.ShopId);
        Assert.NotNull(activatedAt);
        await AssertEnforcedAcrossAllViewsAsync(client, manager, account, owner.ShopId, activatedAt.Value);

        var (serviceId, _) = await AddServiceAsync(owner);
        using (var okSale = await client.PostAsJsonAsync("/api/sales", SaleRequest(serviceId, "switch-on-active-sale")))
        {
            Assert.Equal(HttpStatusCode.Created, okSale.StatusCode);
        }

        await AssertMemberCapacityEnforcedAsync(fixture, owner);
        await AssertSuspensionAndClosureMatrixAsync(fixture, owner, account, serviceId);
        await AssertExpiryEnforcedAsync(fixture, manager, account, owner, clock);
    }

    private static async Task AssertUnprojectedActionsBlockedAsync(EntitlementDeliveryFixture fixture, Merchant owner)
    {
        var staff = await SignInAsync(fixture.Hosts, ShopRole.Staff, owner.ShopId);
        using var suspended = await owner.Client.PatchAsJsonAsync(
            $"/api/shops/{owner.ShopId:D}/members/{staff.UserId:D}",
            new { role = "Staff", status = "Suspended", expectedVersion = 0L });
        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);

        using var sale = await owner.Client.PostAsJsonAsync("/api/sales", SaleRequest(Guid.NewGuid(), "unprojected-sale"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, sale.StatusCode);
        Assert.Equal("Licence.VerificationUnavailable", await CatalogueAdminFixture.CodeAsync(sale));

        using var stock = await owner.Client.PostAsJsonAsync("/api/inventory/inbound", new
        {
            itemName = "Blocked item",
            barcode = Guid.NewGuid().ToString("N"),
            uom = "pcs",
            batchNumber = "LOT-1",
            quantity = 5m,
            totalPurchaseCost = 10m,
            mrp = 5m,
            salesPrice = 4m,
            taxRatePercent = 0m,
            taxIncluded = false,
            purchaseTaxIncluded = false,
        });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, stock.StatusCode);
        Assert.Equal("Licence.VerificationUnavailable", await CatalogueAdminFixture.CodeAsync(stock));

        using var po = await owner.Client.PostAsJsonAsync("/api/purchase-orders", new
        {
            supplierId = Guid.NewGuid(),
            notes = "Blocked draft",
            lines = new[] { new { itemId = Guid.NewGuid(), description = "Blocked item", expectedQuantity = 10, unitCost = 1m } },
        });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, po.StatusCode);
        Assert.Equal("Licence.VerificationUnavailable", await CatalogueAdminFixture.CodeAsync(po));

        using var reinstate = await owner.Client.PatchAsJsonAsync(
            $"/api/shops/{owner.ShopId:D}/members/{staff.UserId:D}",
            new { role = "Staff", status = "Active", expectedVersion = 1L });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reinstate.StatusCode);
        Assert.Equal("Licence.VerificationUnavailable", await CatalogueAdminFixture.CodeAsync(reinstate));
    }

    private static async Task AssertMemberCapacityEnforcedAsync(EntitlementDeliveryFixture fixture, Merchant owner)
    {
        var staff = await SignInAsync(fixture.Hosts, ShopRole.Staff, owner.ShopId);
        using var suspended = await owner.Client.PatchAsJsonAsync(
            $"/api/shops/{owner.ShopId:D}/members/{staff.UserId:D}",
            new { role = "Staff", status = "Suspended", expectedVersion = 0L });
        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);

        using var blocked = await owner.Client.PatchAsJsonAsync(
            $"/api/shops/{owner.ShopId:D}/members/{staff.UserId:D}",
            new { role = "Staff", status = "Active", expectedVersion = 1L });
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal("Licence.MemberCapacityReached", await CatalogueAdminFixture.CodeAsync(blocked));
    }

    private static async Task AssertSuspensionAndClosureMatrixAsync(
        EntitlementDeliveryFixture fixture, Merchant owner, Guid account, Guid serviceId)
    {
        using var security = await RestrictionPropagationTests.SignInSecurityAsync(fixture);
        var path = $"/api/admin/accounts/{account:D}/restrictions";
        var tradingId = await RestrictionReleaseTests.SuspendAsync(security, path, "Shop", owner.ShopId, "Trading");
        await DrainAsync(fixture);

        using (var blocked = await owner.Client.PostAsJsonAsync("/api/sales", SaleRequest(serviceId, "blocked-trading")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
            Assert.Equal("Licence.TradingRestricted", await CatalogueAdminFixture.CodeAsync(blocked));
        }
        using (var history = await owner.Client.GetAsync("/api/sales"))
        {
            Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        }

        var securityId = await RestrictionReleaseTests.SuspendAsync(security, path, "Account", null, "Security");
        await DrainAsync(fixture);

        using (var blockedHistory = await owner.Client.GetAsync("/api/sales"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, blockedHistory.StatusCode);
            Assert.Equal("Licence.SecuritySuspended", await CatalogueAdminFixture.CodeAsync(blockedHistory));
        }

        await ReleaseAsync(security, path, securityId);
        await ReleaseAsync(security, path, tradingId);
        await DrainAsync(fixture);

        await ReviewedShopReopeningTests.CloseShopAsync(owner, account);
        await DrainAsync(fixture);
        using var closedSale = await owner.Client.PostAsJsonAsync("/api/sales", SaleRequest(serviceId, "blocked-closed"));
        Assert.Equal(HttpStatusCode.Forbidden, closedSale.StatusCode);
        Assert.Equal("Licence.TradingRestricted", await CatalogueAdminFixture.CodeAsync(closedSale));
    }

    private static async Task AssertExpiryEnforcedAsync(
        EntitlementDeliveryFixture fixture, SessionRefreshCookieBrowser manager, Guid account, Merchant payer,
        BillingDelegationClock clock)
    {
        var expiring = await CreateTradingShopAsync(fixture.Hosts);
        using var client = expiring.Client;
        await EntitlementDeliveryFixture.LinkAsync(account, payer, expiring);
        var end = clock.Now.AddHours(2);
        await ComplimentaryGrantFixture.GrantAsync(
            manager, account, ComplimentaryGrantFixture.Draft([expiring.ShopId], clock.Now, end, memberAllowance: 2));
        await DrainAsync(fixture);
        var (serviceId, _) = await AddServiceAsync(expiring);

        fixture.Hosts.Fixture.Clock.Now = end;
        using var expired = await client.PostAsJsonAsync("/api/sales", SaleRequest(serviceId, "blocked-expired"));
        Assert.Equal(HttpStatusCode.Forbidden, expired.StatusCode);
        Assert.Equal("Licence.Expired", await CatalogueAdminFixture.CodeAsync(expired));
    }

    private static async Task AssertEnforcedAcrossAllViewsAsync(
        HttpClient merchantClient, SessionRefreshCookieBrowser manager, Guid account, Guid shopId, DateTimeOffset activatedAt)
    {
        var merchantShop = await AccessStatusFixture.ReadAsync(await ShopStatusAsync(merchantClient, shopId));
        Assert.False(merchantShop.GetProperty("observeOnly").GetBoolean());
        Assert.Equal(activatedAt, merchantShop.GetProperty("synchronization").GetProperty("enforcementActivatedAt").GetDateTimeOffset());

        using var merchantAccountResp = await merchantClient.GetAsync($"/api/billing/accounts/{account:D}/subscriptions");
        Assert.Equal(HttpStatusCode.OK, merchantAccountResp.StatusCode);
        var merchantAccount = await merchantAccountResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(merchantAccount.GetProperty("observeOnly").GetBoolean());

        var providerShop = await ComplimentaryGrantFixture.ShopStatusAsync(manager, account, shopId);
        Assert.False(providerShop.GetProperty("observeOnly").GetBoolean());
        Assert.Equal(activatedAt, providerShop.GetProperty("synchronization").GetProperty("enforcementActivatedAt").GetDateTimeOffset());

        using var providerAccountResp = await manager.SendAsync(HttpMethod.Get, $"/api/admin/accounts/{account:D}/status");
        Assert.Equal(HttpStatusCode.OK, providerAccountResp.StatusCode);
        var providerAccount = await providerAccountResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(providerAccount.GetProperty("observeOnly").GetBoolean());

        using var overviewResp = await manager.SendAsync(HttpMethod.Get, AccessTimelineTests.OverviewPath(account, shopId));
        Assert.Equal(HttpStatusCode.OK, overviewResp.StatusCode);
        var overview = await overviewResp.Content.ReadFromJsonAsync<JsonElement>();
        var propagation = Assert.Single(overview.GetProperty("items").EnumerateArray()).GetProperty("propagation");
        Assert.Equal(activatedAt, propagation.GetProperty("enforcementActivatedAt").GetDateTimeOffset());
    }

    private static async Task<DateTimeOffset?> ReadActivationAsync(EntitlementDeliveryFixture fixture, Guid shopId)
    {
        var value = await fixture.MerchantScalarAsync(
            $"SELECT enforcement_activated_at FROM shop_license_states WHERE shop_id = '{shopId:D}'");
        return value is DateTime dt ? new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc)) : null;
    }

    private static object SaleRequest(Guid serviceId, string key) => new
    {
        idempotencyKey = key,
        paymentMethod = "Cash",
        paidAmount = 50m,
        dueAmount = 0m,
        items = new[]
        {
            new
            {
                lineType = "Service",
                serviceId,
                barcode = "SERVICE",
                batchNumber = "",
                itemName = ServiceName,
                quantity = 1m,
                salesPrice = 50m,
                inventoryBatchId = Guid.Empty,
            },
        },
    };
}
