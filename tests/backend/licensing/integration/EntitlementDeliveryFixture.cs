using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Intelibill.Infrastructure.Billing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

internal sealed class EntitlementDeliveryFixture(ShopTrialFixture trial, EntitlementDeliveryTransport transport, HttpClient merchant,
    HttpClient licensing, EntitlementDeliveryTraffic merchantTraffic, EntitlementDeliveryTraffic licensingTraffic) : IAsyncDisposable
{
    internal ShopTrialFixture Trial { get; } = trial;
    internal EntitlementDeliveryTransport Transport { get; } = transport;
    internal EntitlementDeliveryTraffic MerchantTraffic { get; } = merchantTraffic;
    internal EntitlementDeliveryTraffic LicensingTraffic { get; } = licensingTraffic;
    internal Hosts Hosts => Trial.Hosts;
    internal HttpClient MerchantApi { get; } = merchant;
    internal HttpClient LicensingApi { get; } = licensing;
    internal TimeProvider AuthClock => Hosts.Fixture.Clock;
    internal NpgsqlConnectionStringBuilder MerchantDb => Hosts.MerchantDb;

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    internal static async Task<EntitlementDeliveryFixture> StartAsync(LicensingPostgreSqlFixture db, bool browser = false,
        IReadOnlyDictionary<string, string?>? licensingExtras = null, Action<IServiceCollection>? licensingServices = null,
        bool? prepareProvider = null, BillingDelegationClock? businessClock = null, bool observeDelegation = false,
        Action<IServiceCollection>? merchantServices = null, bool liveDelivery = false,
        bool countAllTraffic = false, IReadOnlyDictionary<string, string?>? merchantExtras = null,
        BillingDelegationClock? checkoutClock = null, HttpMessageHandler? razorpayHandler = null)
#pragma warning restore IB1004
    {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var transport = new EntitlementDeliveryTransport();
#pragma warning restore CA2000
        using var consent = TestRsaKeys.Create(TestRsaKeyPurpose.ShopAffiliation);
        var source = ShopAffiliationTests.MerchantSettings(consent);
        var destination = new Dictionary<string, string?>
        {
            ["ShopAffiliationDelivery:PublicKeys:local-affiliation"] = consent.ExportSubjectPublicKeyInfoPem(),
        };
        transport.AddSettings(destination, licensing: true);
        if (!liveDelivery)
        {
            destination["Notifications:PlanInBackground"] = "false";
        }

        foreach (var (name, value) in licensingExtras ?? new Dictionary<string, string?>())
        {
            destination[name] = value;
        }

        transport.AddSettings(source, licensing: false);
        foreach (var (name, value) in merchantExtras ?? new Dictionary<string, string?>())
        {
            source[name] = value;
        }

        var merchantTraffic = new EntitlementDeliveryTraffic(countAllTraffic);
        var licensingTraffic = new EntitlementDeliveryTraffic(countAllTraffic);
        var setup = new ShopTrialHostSetup(
            destination,
            source,
            licensingServices,
            merchantServices,
            PrepareProvider: prepareProvider ?? !browser,
            UseDeliveryOnCatalogue: true,
            BusinessClock: businessClock,
            Transport: transport,
            LicensingTraffic: licensingTraffic,
            MerchantTraffic: merchantTraffic,
            LiveDelivery: liveDelivery,
            CheckoutClock: checkoutClock,
            RazorpayHandler: razorpayHandler);
        var trial = await ShopTrialFixture.StartAsync(db, publish: prepareProvider ?? !browser, browser: browser,
            transport: observeDelegation ? _ => transport.Bridge(licensing: false) : null, setup: setup);
        transport.LeaseClock.Now = BillingAccountsFixture.WholeSecondNow().AddMinutes(1);
        var licensing = trial.Hosts.Licensing.CreateClient();
        var merchant = trial.Hosts.Merchant.CreateClient();
        transport.Connect(trial.Hosts, merchant.BaseAddress!, licensing.BaseAddress!, browser);
        // A slot shares its merchant database across isolated licensing hosts.
        // Leave prior evidence in place and retire only the previous test's outstanding jobs.
        await LicensingPostgreSqlFixture.ExecuteAsync(trial.Hosts.MerchantDb, """
            UPDATE public.entitlement_outbox SET status = 'DeadLetter', lease_token = NULL, lease_expires_at = NULL
            WHERE status IN ('Pending', 'Leased', 'AwaitingAcknowledgement')
            """);
        return new(trial, transport, merchant, licensing, merchantTraffic, licensingTraffic);
    }

    internal static void Configure(
        IServiceCollection services,
        EntitlementDeliveryTransport transport,
        EntitlementDeliveryTraffic traffic,
        bool licensing,
        bool liveDelivery)
    {
        var worker = services.Single(service => service.ServiceType == typeof(IHostedService) &&
            service.ImplementationType == typeof(LeasedHttpDeliveryWorker));
        if (!liveDelivery)
        {
            services.Remove(worker);
            DisableRegistrationWorker(services);
            services.AddKeyedSingleton<TimeProvider>(LeasedHttpDeliveryPump.LeaseClockKey, transport.LeaseClock);
        }
        services.AddHttpClient(LeasedHttpDeliveryPump.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => transport.Bridge(licensing));
        services.AddSingleton<IStartupFilter>(traffic);
    }

    internal static void DisableRegistrationWorker(IServiceCollection services)
    {
        var worker = services.SingleOrDefault(s => s.ServiceType == typeof(IHostedService) &&
            s.ImplementationType?.Name == "ShopRegistrationWorker");
        if (worker is not null)
        {
            services.Remove(worker);
        }
    }

    internal static async Task<Guid> LinkAsync(Guid account, Merchant payer, Merchant owner, Guid? term = null)
    {
        using var response = await payer.Client.PostAsJsonAsync($"/api/billing/accounts/{account:D}/affiliations", new
        {
            operationKey = Guid.NewGuid(),
            shopId = owner.ShopId,
            withoutCoverage = term is null,
            termId = term,
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var request = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requestId").GetGuid();
        var path = $"/api/billing/accounts/{account:D}/affiliations/{owner.ShopId:D}/{request:D}/consent";
        Assert.Equal("Granted", await ShopAffiliationTests.DecideAsync(owner.Client, path, "grant"));
        Assert.Equal("Accepted", await ShopAffiliationTests.DecideAsync(owner.Client, path, "accept"));
        if (owner.Services is not null)
        {
            await using var scope = owner.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ShopAffiliationDelivery>().DrainAsync(CancellationToken.None);
        }
        await ShopAffiliationTests.WaitForConsentAsync(owner.Client, path, "Applied");
        return request;
    }

    internal async Task<bool> DeliverAsync(bool source)
    {
        await using var scope = (source ? Hosts.Licensing.Services : Hosts.Merchant.Services).CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LeasedHttpDeliveryPump>().DeliverOneAsync(CancellationToken.None);
    }

    internal async Task ScanAsync(bool source)
    {
        await using var scope = (source ? Hosts.Licensing.Services : Hosts.Merchant.Services).CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<LeasedHttpDeliveryPump>().QueueDueAsync(CancellationToken.None);
    }

    internal async Task DrainAsync(bool source)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (!await DeliverAsync(source))
            {
                return;
            }
        }

        Assert.Fail("Fixture delivery queue did not drain.");
    }

    internal async Task<EntitlementSnapshotV1> LatestSnapshotAsync(Guid shop)
    {
        var body = (byte[])(await SourceScalarAsync($"""
            SELECT m.payload FROM entitlement_messages m JOIN entitlement_snapshots s USING (event_id)
            WHERE s.shop_id = '{shop:D}' ORDER BY s.shop_revision DESC LIMIT 1
            """))!;
        return JsonSerializer.Deserialize<EntitlementSnapshotV1>(body, EntitlementSnapshotsV1.Json)!;
    }

    internal Task<object?> SourceScalarAsync(string sql) =>
        LicensingPostgreSqlFixture.ReadScalarAsync(Hosts.LicensingOwner, sql);

    internal Task<object?> MerchantScalarAsync(string sql) =>
        LicensingPostgreSqlFixture.ReadScalarAsync(MerchantDb, sql);

    internal async Task<(HttpResponseMessage Http, EntitlementAcknowledgementV1? Acknowledgement)> SendAsync(
        EntitlementSnapshotV1 snapshot)
    {
        using var request = await Transport.SignedAsync(snapshot, AuthClock);
        var http = await MerchantApi.SendAsync(request);
        var ack = http.IsSuccessStatusCode
            ? await http.Content.ReadFromJsonAsync<EntitlementAcknowledgementV1>(EntitlementSnapshotsV1.Json) : null;
        return (http, ack);
    }

    public async ValueTask DisposeAsync()
    {
        MerchantApi.Dispose();
        LicensingApi.Dispose();
        await Trial.DisposeAsync();
        Transport.Dispose();
    }
}
