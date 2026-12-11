using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ShopAffiliationTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task NamedLiveOwner_GrantsDurableConsentForExactRequest()
    {
        await using var host = await StartAsync();
        using var payer = host.Merchant.CreateClient();
        using var owner = host.Merchant.CreateClient();
        await SignInAsync(host, payer);
        var shop = await SignInAsync(host, owner, withShop: true);
        var account = await CreateAccountAsync(payer);
        var request = await RequestAsync(payer, account, shop);
        var path = ConsentPath(account, shop, request);
        using var denied = await payer.GetAsync(path);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        using var granted = await owner.PostAsJsonAsync(path + "/grant", new { operationKey = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.OK, granted.StatusCode);
        Assert.Equal("Granted", (await owner.GetFromJsonAsync<JsonElement>(path)).GetProperty("status").GetString());
    }

    private async Task<Hosts> StartAsync(
        Func<HttpMessageHandler, HttpMessageHandler>? transport = null,
        RSA? deliveryKey = null,
        int licensingPoolSize = 1,
        LicensingSlotLease? slot = null)
    {
        var ownsSlot = slot is null;
        var leasedSlot = slot ?? await database.AcquireSlotAsync();
        BillingDelegationFixture? fixture = null;
        try
        {
            await database.PrepareMerchantAsync(leasedSlot);
            await LicensingPostgreSqlFixture.ExecuteAsync(
                database.Bootstrap(LicensingPostgreSqlFixture.MerchantDatabase, leasedSlot),
                "TRUNCATE public.rate_limit_buckets");
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            fixture = await BillingDelegationFixture.CreateAsync(database, leasedSlot);
#pragma warning restore CA2000
            fixture.Clock.Now = BillingAccountsFixture.WholeSecondNow();
            using var generatedKey = deliveryKey is null ? TestRsaKeys.Create(TestRsaKeyPurpose.ShopAffiliation) : null;
            var delivery = deliveryKey ?? generatedKey!;
            var settings = LicensingSettings(fixture, delivery);
            settings["LicensingDatabase:MaxPoolSize"] = licensingPoolSize.ToString(CultureInfo.InvariantCulture);

            if (leasedSlot.CanUseHostPool && deliveryKey is null)
            {
                settings.TryAdd("Payments:ReconcileInBackground", "false");
                var hostPool = leasedSlot.HostPool;
                var pooledLicensing = hostPool.AcquireLicensingHost(
                    fixture.Runtime,
                    settings,
                    fixture.Clock,
                    fixture.Clock,
                    new LicensingHostOptions(PublishEntitlements: true));
                var delegationHandler = transport?.Invoke(pooledLicensing.Api.Server.CreateHandler())
                    ?? pooledLicensing.Api.Server.CreateHandler();
                var pooledMerchant = hostPool.AcquireMerchantHost(
                    fixture,
                    MerchantSettings(delivery),
                    fixture.Clock,
                    fixture.Clock,
                    delegationHandler,
                    new MerchantHostDelivery());
                return new Hosts(
                    fixture,
                    pooledLicensing.Api,
                    pooledMerchant.Api,
                    database,
                    leasedSlot,
                    ownsSlot,
                    OwnsLicensing: false,
                    OwnsMerchant: false,
                    OnDispose: async () =>
                    {
                        LicensingClassHostPool.ReleaseMerchantHost(pooledMerchant);
                        await hostPool.ReleaseLicensingHostAsync(pooledLicensing);
                    });
            }

#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            var licensing = BillingAccountsFixture.LicensingApi(fixture, settings: settings);
#pragma warning restore CA2000
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            var merchant = fixture.MerchantApi(
                handler: () => transport?.Invoke(licensing.Server.CreateHandler()) ?? licensing.Server.CreateHandler(),
                configure: services => services.AddSingleton<TimeProvider>(fixture.Clock),
                settings: MerchantSettings(delivery));
#pragma warning restore CA2000
            return new Hosts(fixture, licensing, merchant, database, leasedSlot, ownsSlot);
        }
        catch
        {
            await DisposeFailedStartupAsync(ownsSlot, leasedSlot, fixture);
            throw;
        }
    }

    private static async Task DisposeFailedStartupAsync(
        bool ownsSlot,
        LicensingSlotLease leasedSlot,
        BillingDelegationFixture? fixture)
    {
        if (fixture is not null)
        {
            await fixture.DisposeAsync();
        }

        if (ownsSlot)
        {
            leasedSlot.Dispose();
        }
    }

    internal static Dictionary<string, string?> LicensingSettings(BillingDelegationFixture fixture, RSA key)
    {
        var settings = fixture.LicensingSettings();
        settings["ShopAffiliationDelivery:PublicKeys:local-affiliation"] = key.ExportSubjectPublicKeyInfoPem();
        return settings;
    }

    internal static Dictionary<string, string?> MerchantSettings(RSA key) => new()
    {
        ["ShopAffiliationDelivery:LocalKeyId"] = "local-affiliation",
        ["ShopAffiliationDelivery:LocalPrivateKeyPem"] = key.ExportPkcs8PrivateKeyPem(),
    };

    private static async Task<Guid> SignInAsync(Hosts host, HttpClient client, bool withShop = false)
    {
        var email = BillingAccountsFixture.UniqueEmail();
        var user = await BillingDelegationTests.SeedMerchantAsync(host.Merchant.Services, email);
        var shopId = Guid.Empty;
        if (withShop)
        {
            await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(host.MerchantDb.ConnectionString)
                .UseSnakeCaseNamingConvention().Options);
            var shop = Shop.Create("Fixture Shop", "Fixture Road", "Bengaluru", "Karnataka", "560001", null, null, null);
            db.Shops.Add(shop);
            db.ShopMemberships.Add(ShopMembership.Create(shop.Id, user, ShopRole.Owner, true));
            await db.SaveChangesAsync();
            shopId = shop.Id;
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await BillingDelegationTests.LoginAsync(client, email));
        return shopId;
    }

    private static async Task<Guid> CreateAccountAsync(HttpClient payer)
    {
        using var response = await payer.PostAsJsonAsync(
            "/api/billing/accounts",
            new { operationKey = Guid.NewGuid(), name = "Fixture Payer" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accountId").GetGuid();
    }

    private static async Task<Guid> RequestAsync(HttpClient payer, Guid account, Guid shop, Guid? termId = null)
    {
        using var response = await payer.PostAsJsonAsync($"/api/billing/accounts/{account:D}/affiliations", new
        {
            operationKey = Guid.NewGuid(),
            shopId = shop,
            termId,
            withoutCoverage = termId is null,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requestId").GetGuid();
    }

    private static string ConsentPath(Guid account, Guid shop, Guid request) =>
        $"/api/billing/accounts/{account:D}/affiliations/{shop:D}/{request:D}/consent";

    private sealed record Hosts(
        BillingDelegationFixture Fixture,
        LicensingApiFactory Licensing,
        MerchantStartupProbeFactory Merchant,
        LicensingPostgreSqlFixture Database,
        LicensingSlotLease Slot,
        bool OwnsSlot,
        bool OwnsLicensing = true,
        bool OwnsMerchant = true,
        Func<ValueTask>? OnDispose = null) : IAsyncDisposable
    {
        internal NpgsqlConnectionStringBuilder MerchantDb =>
            Database.Bootstrap(LicensingPostgreSqlFixture.MerchantDatabase, Slot);

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (OnDispose is not null)
                {
                    await OnDispose();
                }

                if (OwnsMerchant)
                {
                    await Merchant.DisposeAsync();
                }

                if (OwnsLicensing)
                {
                    await Licensing.DisposeAsync();
                }

                await Fixture.DisposeAsync();
            }
            finally
            {
                if (OwnsSlot)
                {
                    Slot.Dispose();
                }
            }
        }
    }
}
