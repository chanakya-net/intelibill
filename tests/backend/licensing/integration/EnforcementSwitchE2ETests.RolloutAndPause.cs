using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Delivery;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;
using static Intelibill.Licensing.Integration.Tests.EnforcementAcceptanceTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class EnforcementSwitchE2ETests
{
    [Fact]
    public async Task PriorObserveOnlyShopsActivateIdempotentlyViaSweepAndSnapshotWhenSwitchEnables()
    {
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(
            database, businessClock: clock, merchantServices: _ => { });
        var shopA = await CreateTradingShopAsync(fixture.Hosts);
        var shopB = await CreateTradingShopAsync(fixture.Hosts);
        using var clientA = shopA.Client;
        using var clientB = shopB.Client;
        var account = await CreateAccountAsync(clientA);
        var manager = fixture.Trial.CatalogueManager!;
        await EntitlementDeliveryFixture.LinkAsync(account, shopA, shopA);
        await EntitlementDeliveryFixture.LinkAsync(account, shopA, shopB);
        await ComplimentaryGrantFixture.GrantAsync(
            manager, account, ComplimentaryGrantFixture.Draft([shopA.ShopId, shopB.ShopId], clock.Now, clock.Now.AddDays(5)));
        await DrainAsync(fixture);

        Assert.Null(await ReadActivationAsync(fixture, shopA.ShopId));
        Assert.Null(await ReadActivationAsync(fixture, shopB.ShopId));
        Assert.True((await AccessStatusFixture.ReadAsync(await ShopStatusAsync(clientA, shopA.ShopId)))
            .GetProperty("observeOnly").GetBoolean());

        await using var restarted = RestartMerchantHost(fixture, enforcementEnabled: true);
        using var restartedClientA = await SignInOnHostAsync(restarted.Api, shopA.Email);

        // Path 1: superseded/same-revision snapshot (new EventId) activates shopB without sweep.
        var snapshotB = (await fixture.LatestSnapshotAsync(shopB.ShopId)) with { EventId = Guid.NewGuid() };
        using var signedB = await fixture.Transport.SignedAsync(snapshotB, fixture.AuthClock);
        using var responseB = await restarted.Client.SendAsync(signedB);
        Assert.True(responseB.IsSuccessStatusCode, await responseB.Content.ReadAsStringAsync());
        var activatedB = await ReadActivationAsync(fixture, shopB.ShopId);
        Assert.NotNull(activatedB);
        Assert.Null(await ReadActivationAsync(fixture, shopA.ShopId));

        // Path 2: activation sweep activates shopA, queues reconciliation, and licensing learns of activation.
        fixture.Hosts.Fixture.Clock.Now += TimeSpan.FromSeconds(5);
        await ScanMerchantAsync(restarted.Api);
        await DrainBidirectionalAsync(fixture, restarted.Api);

        var activatedA = await ReadActivationAsync(fixture, shopA.ShopId);
        Assert.NotNull(activatedA);
        Assert.Equal(activatedB, await ReadActivationAsync(fixture, shopB.ShopId));

        // Re-running sweep and snapshot delivery is idempotent and never alters enforcement_activated_at.
        fixture.Hosts.Fixture.Clock.Now += TimeSpan.FromSeconds(5);
        await ScanMerchantAsync(restarted.Api);
        await DrainBidirectionalAsync(fixture, restarted.Api);
        Assert.Equal(activatedA, await ReadActivationAsync(fixture, shopA.ShopId));
        Assert.Equal(activatedB, await ReadActivationAsync(fixture, shopB.ShopId));

        await AssertEnforcedAcrossAllViewsAsync(restartedClientA, manager, account, shopA.ShopId, activatedA.Value);
    }

    [Fact]
    public async Task SafePauseOnToOffRestartKeepsEnforcedShopsRestrictedWhileNewShopsStayObserveOnly()
    {
        using var permitKey = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
        var merchantSettings = new Dictionary<string, string?>
        {
            ["Licensing:EnforcementEnabled"] = "true",
            ["OfflineLicensePermit:LocalKeyId"] = "safe-pause-permit",
            ["OfflineLicensePermit:LocalPrivateKeyPem"] = permitKey.ExportPkcs8PrivateKeyPem(),
        };
        await using var purchase = await SimulatorPurchaseFixture.StartAsync(
            database, clock, merchantExtras: merchantSettings, merchantServices: _ => { });
        var fixture = purchase.Delivery;

        var shopA = await CreateTradingShopAsync(fixture.Hosts);
        var shopSecurity = await CreateTradingShopAsync(fixture.Hosts);
        using var clientA = shopA.Client;
        using var clientSecurity = shopSecurity.Client;
        var account = await CreateAccountAsync(clientA);
        await EntitlementDeliveryFixture.LinkAsync(account, shopA, shopA);
        await EntitlementDeliveryFixture.LinkAsync(account, shopA, shopSecurity);
        await DrainAsync(fixture);
        var purchaseNow = BillingAccountsFixture.WholeSecondNow();
        if (purchaseNow < clock.Now)
        {
            purchaseNow = clock.Now;
        }

        clock.Now = purchaseNow;
        fixture.Hosts.Fixture.Clock.Now = purchaseNow;
        fixture.Transport.LeaseClock.Now = purchaseNow.AddMinutes(1);

        var (orderId, confirmationId, refundId) = await CompletePaidOrderAndPendingRefundAsync(
            fixture, shopA, shopSecurity, account);
        var (serviceId, saleId) = await CreateCommittedSaleAndOfflineWorkAsync(fixture, shopA);

        using var security = await RestrictionPropagationTests.SignInSecurityAsync(fixture);
        var restrictionPath = $"/api/admin/accounts/{account:D}/restrictions";
        await RestrictionReleaseTests.SuspendAsync(security, restrictionPath, "Shop", shopA.ShopId, "Trading");
        await RestrictionReleaseTests.SuspendAsync(security, restrictionPath, "Shop", shopSecurity.ShopId, "Security");
        await DrainAsync(fixture);

        var activatedA = await ReadActivationAsync(fixture, shopA.ShopId);
        var activatedSec = await ReadActivationAsync(fixture, shopSecurity.ShopId);
        Assert.NotNull(activatedA);
        Assert.NotNull(activatedSec);

        // Flip Licensing:EnforcementEnabled -> false and restart the merchant host against the same DB.
        await using var restarted = RestartMerchantHost(fixture, enforcementEnabled: false);
        using var restartedA = await SignInOnHostAsync(restarted.Api, shopA.Email);
        using var restartedSec = await SignInOnHostAsync(restarted.Api, shopSecurity.Email);

        Assert.Equal(activatedA, await ReadActivationAsync(fixture, shopA.ShopId));
        Assert.Equal(activatedSec, await ReadActivationAsync(fixture, shopSecurity.ShopId));
        await AssertPausedEnforcedRestrictionsAsync(
            fixture, security, restartedA, restartedSec, account, shopA.ShopId, shopSecurity.ShopId,
            serviceId, saleId, orderId, confirmationId, refundId);
        await AssertNewShopAfterPauseStaysObserveOnlyAsync(fixture, restarted, security, account, shopA.Email);
    }

    private static async Task<(Guid OrderId, Guid ConfirmationId, Guid RefundId)> CompletePaidOrderAndPendingRefundAsync(
        EntitlementDeliveryFixture fixture, Merchant shopA, Merchant shopSecurity, Guid account)
    {
        var plan = await CheckoutQuoteTests.PublishPlanAsync(fixture.Trial);
        var quote = await CheckoutQuoteTests.CreateQuoteAsync(shopA.Client, account,
            new CreateCheckoutQuoteV1(Guid.NewGuid(), plan, "Month", [shopA.ShopId, shopSecurity.ShopId], 0, 1));
        using var accepted = await shopA.Client.PostAsJsonAsync(
            CheckoutQuoteTests.AcceptPath(quote), CheckoutQuoteTests.Accept(quote));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var acceptedQuote = (await accepted.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!;

        var attempt = (await SimulatorPurchaseFixture.StartAsync(shopA.Client, acceptedQuote, HttpStatusCode.Created))
            .GetProperty("attemptId").GetGuid();
        await SimulatorPurchaseFixture.CaptureAsync(shopA.Client, acceptedQuote, attempt);
        var verified = await SimulatorPurchaseFixture.VerifyAsync(shopA.Client, acceptedQuote, attempt);
        SimulatorPurchaseFixture.AssertStatus(verified, "Verified", "Fulfilled", "Applying");
        await DrainAsync(fixture);

        var confirmationId = await RefundRequestTests.ConfirmationIdAsync(shopA.Client, account, acceptedQuote.OrderId);
        using var refundResp = await RefundRequestTests.PostRefundAsync(shopA.Client, account,
            RefundRequestTests.RequestBody(acceptedQuote.OrderId, confirmationId, 1000L, "Safe pause refund check"));
        Assert.Equal(HttpStatusCode.OK, refundResp.StatusCode);
        var refundId = (await refundResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refundRequestId").GetGuid();
        return (acceptedQuote.OrderId, confirmationId, refundId);
    }

    private static async Task<(Guid ServiceId, Guid SaleId)> CreateCommittedSaleAndOfflineWorkAsync(
        EntitlementDeliveryFixture fixture, Merchant shopA)
    {
        var (serviceId, _) = await AddServiceAsync(shopA);
        using var saleResp = await shopA.Client.PostAsJsonAsync("/api/sales", SaleRequest(serviceId, "safe-pause-committed"));
        var saleId = (await ReadAsync(saleResp, HttpStatusCode.Created)).GetProperty("saleId").GetGuid();

        using var stock = await shopA.Client.PostAsJsonAsync("/api/inventory/inbound", new
        {
            itemName = "Safe pause stock",
            barcode = Guid.NewGuid().ToString("N"),
            uom = "pcs",
            batchNumber = "LOT-SP",
            quantity = 10m,
            totalPurchaseCost = 10m,
            mrp = 2m,
            salesPrice = 2m,
            taxRatePercent = 0m,
            taxIncluded = false,
            purchaseTaxIncluded = false,
        });
        Assert.True(stock.IsSuccessStatusCode, await stock.Content.ReadAsStringAsync());

        // Permit issuance requires clock >= snapshot completion time.
        await DevicePermitObservationTests.Run.IssuePermitAsync(shopA, "safe-pause-till");
        await DrainAsync(fixture);
        return (serviceId, saleId);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
#pragma warning disable IDE0060 // Retain the parameter for caller and signature compatibility.
    private static async Task AssertPausedEnforcedRestrictionsAsync(
        EntitlementDeliveryFixture fixture, SessionRefreshCookieBrowser security,
        HttpClient restartedA, HttpClient restartedSec, Guid account, Guid shopAId, Guid shopSecId,
        Guid serviceId, Guid saleId, Guid orderId, Guid confirmationId, Guid refundId)
#pragma warning restore IDE0060
#pragma warning restore IB1004
    {
        var statusA = await AccessStatusFixture.ReadAsync(await ShopStatusAsync(restartedA, shopAId));
        Assert.False(statusA.GetProperty("observeOnly").GetBoolean());
        var authA = await ReadAsync(await restartedA.GetAsync(AuthorityPath(shopAId)), HttpStatusCode.Forbidden);
        Assert.True(authA.GetProperty("enforced").GetBoolean());
        Assert.Equal("Licence.TradingRestricted", authA.GetProperty("code").GetString());

        using (var blockedSale = await restartedA.PostAsJsonAsync("/api/sales", SaleRequest(serviceId, "after-pause-blocked")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, blockedSale.StatusCode);
            Assert.Equal("Licence.TradingRestricted", await CatalogueAdminFixture.CodeAsync(blockedSale));
        }
        using (var blockedSec = await restartedSec.GetAsync("/api/sales"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, blockedSec.StatusCode);
            Assert.Equal("Licence.SecuritySuspended", await CatalogueAdminFixture.CodeAsync(blockedSec));
        }

        // Committed outcomes, billing documents, refund history, audit logs and historical/offline recovery stay accessible.
        using (var committed = await restartedA.GetAsync($"/api/sales/{saleId:D}"))
        {
            Assert.Equal(HttpStatusCode.OK, committed.StatusCode);
        }

        Assert.Equal(confirmationId, await RefundRequestTests.ConfirmationIdAsync(restartedA, account, orderId));
        using (var doc = await restartedA.GetAsync(
            $"/api/billing/accounts/{account:D}/orders/{orderId:D}/payment/confirmations/{confirmationId:D}/document"))
        {
            Assert.Equal(HttpStatusCode.OK, doc.StatusCode);
        }

        using (var refunds = await restartedA.GetAsync(RefundRequestTests.RefundsPath(account)))
        {
            Assert.Equal(HttpStatusCode.OK, refunds.StatusCode);
            Assert.Contains(refundId.ToString("D"), await refunds.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        }
        using (var sync = await restartedA.PostAsJsonAsync(
            "/api/sales/offline-sync", OfflineSyncRequest("safe-pause-till", fixture.Hosts.Fixture.Clock.Now)))
        {
            Assert.Equal(HttpStatusCode.OK, sync.StatusCode);
        }
        using (var overview = await security.SendAsync(HttpMethod.Get, AccessTimelineTests.OverviewPath(account)))
        {
            Assert.Equal(HttpStatusCode.OK, overview.StatusCode);
        }

        Assert.True((long)(await fixture.SourceScalarAsync("SELECT count(*) FROM provider_audit_events"))! > 0);
    }

    private static async Task AssertNewShopAfterPauseStaysObserveOnlyAsync(
        EntitlementDeliveryFixture fixture, RestartedMerchant restarted, SessionRefreshCookieBrowser security,
        Guid account, string payerEmail)
    {
        var hostsWithRestarted = fixture.Hosts with { Merchant = restarted.Api };
        var shopB = await CreateTradingShopAsync(hostsWithRestarted);
        using var clientB = shopB.Client;
        var (serviceB, _) = await AddServiceAsync(shopB);

        using var payerClient = await SignInOnHostAsync(restarted.Api, payerEmail);
        var linkShopB = shopB with { Services = restarted.Api.Services };
        var linkPayer = new Merchant(Guid.Empty, Guid.Empty, payerClient, payerEmail) { Services = restarted.Api.Services };
        await EntitlementDeliveryFixture.LinkAsync(account, linkPayer, linkShopB);
        await RestrictionReleaseTests.SuspendAsync(
            security, $"/api/admin/accounts/{account:D}/restrictions", "Shop", shopB.ShopId, "Trading");
        await DrainBidirectionalAsync(fixture, restarted.Api);

        Assert.Null(await ReadActivationAsync(fixture, shopB.ShopId));
        var statusB = await AccessStatusFixture.ReadAsync(await ShopStatusAsync(clientB, shopB.ShopId));
        Assert.True(statusB.GetProperty("observeOnly").GetBoolean());
        var authB = await ReadAsync(await clientB.GetAsync(AuthorityPath(shopB.ShopId)), HttpStatusCode.Forbidden);
        Assert.False(authB.GetProperty("enforced").GetBoolean());

        using var allowed = await clientB.PostAsJsonAsync("/api/sales", SaleRequest(serviceB, "after-pause-new-shop-sale"));
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
    }

    private static RestartedMerchant RestartMerchantHost(EntitlementDeliveryFixture fixture, bool enforcementEnabled)
    {
        var existingConfig = fixture.Hosts.Merchant.Services.GetRequiredService<IConfiguration>();
        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Licensing:EnforcementEnabled"] = enforcementEnabled ? "true" : "false",
            ["BillingChangeHints:Enabled"] = "false",
        };
        foreach (var section in new[]
        {
            EntitlementSnapshotsV1.Section,
            "ShopAffiliationDelivery",
            ShopTrialsV1.DeliverySection,
            "OfflineLicensePermit",
        })
        {
            CopySection(existingConfig, section, settings);
        }

        var api = fixture.Hosts.Fixture.MerchantApi(
            "https://licensing.test",
            handler: () => fixture.Hosts.Licensing.Server.CreateHandler(),
            configure: services =>
            {
                services.AddKeyedSingleton<TimeProvider>(ShopTrialsV1.DeliverySection, fixture.Hosts.StatusClock);
                EntitlementDeliveryFixture.Configure(
                    services, fixture.Transport, fixture.MerchantTraffic, licensing: false, liveDelivery: false);
                // Register the unkeyed TimeProvider after keyed clock descriptors so Lamar resolves it as default.
                services.AddSingleton<TimeProvider>(fixture.Hosts.Fixture.Clock);
            },
            settings: settings);
        var client = api.CreateClient();
        fixture.Transport.Connect(
            fixture.Hosts with { Merchant = api }, client.BaseAddress!, fixture.LicensingApi.BaseAddress!, browser: false);
        return new RestartedMerchant(api, client);
    }

    private static void CopySection(IConfiguration config, string prefix, Dictionary<string, string?> target)
    {
        foreach (var entry in config.GetSection(prefix).AsEnumerable(makePathsRelative: false))
        {
            if (entry.Value is not null)
            {
                target[entry.Key] = entry.Value;
            }
        }
    }

    private static async Task<HttpClient> SignInOnHostAsync(MerchantStartupProbeFactory api, string email)
    {
        var client = api.CreateClient();
        var token = await BillingDelegationTests.LoginAsync(client, email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task ScanMerchantAsync(MerchantStartupProbeFactory merchant)
    {
        await using var scope = merchant.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<LeasedHttpDeliveryPump>().QueueDueAsync(CancellationToken.None);
    }

    private static async Task DrainBidirectionalAsync(EntitlementDeliveryFixture fixture, MerchantStartupProbeFactory merchant)
    {
        for (var round = 0; round < 4; round++)
        {
            await DrainMerchantAsync(merchant);
            await fixture.DrainAsync(source: true);
        }
        await DrainMerchantAsync(merchant);
    }

    private static async Task DrainMerchantAsync(MerchantStartupProbeFactory merchant)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            await using var scope = merchant.Services.CreateAsyncScope();
            if (!await scope.ServiceProvider.GetRequiredService<LeasedHttpDeliveryPump>().DeliverOneAsync(CancellationToken.None))
            {
                return;
            }
        }
        Assert.Fail("Restarted merchant delivery queue did not drain.");
    }

    private static object OfflineSyncRequest(string deviceId, DateTimeOffset soldAt) => new
    {
        deviceId,
        sales = new[]
        {
            new
            {
                clientSaleId = Guid.NewGuid().ToString("N"),
                invoiceNumber = "A/2627/9" + Random.Shared.Next(10000, 99999),
                soldAt,
                customerName = "Walk-in Meera",
                paymentMethod = 0,
                paidAmount = 0m,
                dueAmount = 0m,
                subtotalBeforeDiscount = 0m,
                totalBeforeDiscount = 0m,
                totalDiscountAmount = 0m,
                totalTaxAmount = 0m,
                totalAmount = 0m,
                saleDiscountOverrideType = 0,
                saleDiscountOverrideValue = 0m,
                items = Array.Empty<object>(),
            },
        },
    };

    private sealed class RestartedMerchant(MerchantStartupProbeFactory api, HttpClient client) : IAsyncDisposable
    {
        internal MerchantStartupProbeFactory Api { get; } = api;
        internal HttpClient Client { get; } = client;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Api.DisposeAsync();
        }
    }
}
