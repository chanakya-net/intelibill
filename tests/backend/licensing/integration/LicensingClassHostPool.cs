using System.Collections.Concurrent;
using System.Text;
using Intelibill.Infrastructure.Billing;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Options;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Delivery;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

internal sealed record LicensingHostOptions(
    bool PublishEntitlements,
    TimeProvider? CheckoutClock = null,
    bool UseDelivery = false,
    EntitlementDeliveryTransport? Transport = null,
    EntitlementDeliveryTraffic? Traffic = null,
    HttpMessageHandler? RazorpayHandler = null)
{
    public bool LiveDelivery { get; init; }
}

internal sealed record MerchantHostDelivery(
    bool UseDelivery = false,
    EntitlementDeliveryTransport? Transport = null,
    EntitlementDeliveryTraffic? Traffic = null);

/// <summary>
/// Reuses ASP.NET Core test hosts across sequential tests within one xUnit test class. Each test still
/// gets its own isolated licensing PostgreSQL database, clocks, mailer, HTTP bridges and traffic counters;
/// only the expensive host/DI/endpoint-compilation lifecycle is amortized across the class.
/// </summary>
internal sealed partial class LicensingClassHostPool : IAsyncDisposable
{
    private const string FixedAdminFixtureId = "11111111-1111-1111-1111-111111111111";
    private const int MaxPooledHostsPerKind = 4;
    private const int MaxPooledMerchantHosts = 6;
    private static readonly ConcurrentDictionary<int, byte> TrackedPoolSizes = new(
    [
        new KeyValuePair<int, byte>(1, 0),
        new KeyValuePair<int, byte>(4, 0),
        new KeyValuePair<int, byte>(8, 0),
    ]);

    internal static IEnumerable<int> KnownPoolSizes => TrackedPoolSizes.Keys;

    private readonly Dictionary<string, PooledCatalogueHost> _catalogueHosts = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, PooledLicensingHost> _licensingHosts = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, PooledMerchantHost> _merchantHosts = [with(StringComparer.Ordinal)];

#pragma warning disable CA2000 // The shared pool retains the host and its handlers across test leases.
    internal PooledCatalogueHost AcquireCatalogueHost(
        NpgsqlConnectionStringBuilder runtime,
        Dictionary<string, string?> settings,
        OwnerBootstrapTests.TestClock clock,
        AuditHistoryTests.FixtureMailer mailer,
        TimeProvider? statusClock,
        LicensingHostOptions options)
    {
        var useRazorpayHandler = options.RazorpayHandler is not null;
        var key = BuildKey(useRazorpayHandler ? "cat-rzp" : "cat", settings, options.UseDelivery, options.PublishEntitlements);
        var pooledConn = BuildPooledLicensingConnectionString(runtime, maxPoolSize: 8);
        if (!_catalogueHosts.TryGetValue(key, out var host))
        {
            var hostSettings = new Dictionary<string, string?>(settings, StringComparer.Ordinal)
            {
                ["AdminFixtures:AdminId"] = FixedAdminFixtureId,
            };
            hostSettings.TryAdd("Notifications:PlanInBackground", "false");
            hostSettings.TryAdd("Payments:ReconcileInBackground", "false");
            var dbSlot = new SwappableLicensingDatabase(pooledConn);
            var clockSlot = new SwappableTimeProvider(clock);
            var statusClockSlot = new SwappableTimeProvider(statusClock ?? clock);
            var checkoutClockSlot = new SwappableTimeProvider(options.CheckoutClock ?? clock);
            var pendingLeaseClockSlot = new SwappableTimeProvider(options.CheckoutClock ?? TimeProvider.System);
            var leaseClockSlot = new SwappableTimeProvider((TimeProvider?)options.Transport?.LeaseClock ?? clock);
            var mailerSlot = new SwappableAdminMailer();
            var entitlementSlot = new SwappableHttpMessageHandler();
            var razorpaySlot = new SwappableHttpMessageHandler();
            var trafficSlot = new SwappableTrafficFilter();

            var api = new LicensingApiFactory(
                runtime,
                clock: clockSlot,
                settings: hostSettings,
                databaseSlot: dbSlot,
                configure: services =>
                {
                    services.AddSingleton<IAdminInvitationMailer>(mailerSlot);
                    services.AddKeyedSingleton<TimeProvider>(AccessStatusFixture.StatusClockKey, statusClockSlot);
                    services.AddKeyedSingleton<TimeProvider>(CheckoutOrdersV1.Policy, checkoutClockSlot);
                    services.AddKeyedSingleton<TimeProvider>("pending-payment-lease", pendingLeaseClockSlot);
                    ConfigureLicensingServices(services, options, entitlementSlot, leaseClockSlot, trafficSlot, razorpaySlot);
                });

            host = new PooledCatalogueHost(
                key,
                api,
                dbSlot,
                clockSlot,
                statusClockSlot,
                checkoutClockSlot,
                pendingLeaseClockSlot,
                leaseClockSlot,
                mailerSlot,
                entitlementSlot,
                razorpaySlot,
                trafficSlot,
                SnapshotSettings(hostSettings));
            _catalogueHosts[key] = host;
            TrimOverflow(_catalogueHosts, key, static item => item.Api);
        }

        host.Database.Set(pooledConn);
        host.Clock.Set(clock);
        host.StatusClock.Set(statusClock ?? clock);
        host.CheckoutClock.Set(options.CheckoutClock ?? clock);
        host.PendingLeaseClock.Set(options.CheckoutClock ?? TimeProvider.System);
        host.LeaseClock.Set((TimeProvider?)options.Transport?.LeaseClock ?? clock);
        host.Mailer.Set(mailer);
        host.EntitlementHandler.Set(
            options.UseDelivery && options.Transport is not null ? options.Transport.Bridge(licensing: true) : null);
        host.RazorpayHandler.Set(options.RazorpayHandler);
        host.Traffic.Set(options.Traffic);
        return host;
    }
#pragma warning restore CA2000

#pragma warning disable CA2000 // The shared pool retains the host and its handlers across test leases.
    internal PooledLicensingHost AcquireLicensingHost(
        NpgsqlConnectionStringBuilder runtime,
        Dictionary<string, string?> settings,
        TimeProvider clock,
        TimeProvider businessClock,
        LicensingHostOptions options)
    {
        var useRazorpayHandler = options.RazorpayHandler is not null;
        var key = BuildKey(useRazorpayHandler ? "lic-rzp" : "lic", settings, options.UseDelivery, options.PublishEntitlements);
        var maxPool = settings.TryGetValue("LicensingDatabase:MaxPoolSize", out var raw) && int.TryParse(raw, out var parsed)
            ? parsed
            : 8;
        var maxAutoPrepare = settings.TryGetValue("LicensingDatabase:MaxAutoPrepare", out var rawPrepare)
            && int.TryParse(rawPrepare, out var parsedPrepare)
            ? parsedPrepare
            : LicensingDatabaseOptions.DefaultMaxAutoPrepare;
        var pooledConn = BuildPooledLicensingConnectionString(runtime, maxPool, maxAutoPrepare);
        if (!_licensingHosts.TryGetValue(key, out var host))
        {
            var hostSettings = new Dictionary<string, string?>(settings, StringComparer.Ordinal);
            hostSettings.TryAdd("Notifications:PlanInBackground", "false");
            hostSettings.TryAdd("Payments:ReconcileInBackground", "false");
            var dbSlot = new SwappableLicensingDatabase(pooledConn);
            var clockSlot = new SwappableTimeProvider(clock);
            var statusClockSlot = new SwappableTimeProvider(businessClock);
            var trialClockSlot = new SwappableTimeProvider(businessClock);
            var checkoutClockSlot = new SwappableTimeProvider(options.CheckoutClock ?? clock);
            var pendingLeaseClockSlot = new SwappableTimeProvider(options.CheckoutClock ?? TimeProvider.System);
            var leaseClockSlot = new SwappableTimeProvider((TimeProvider?)options.Transport?.LeaseClock ?? clock);
            var entitlementSlot = new SwappableHttpMessageHandler();
            var razorpaySlot = new SwappableHttpMessageHandler();
            var trafficSlot = new SwappableTrafficFilter();

            var api = new LicensingApiFactory(
                runtime,
                clock: clockSlot,
                settings: hostSettings,
                databaseSlot: dbSlot,
                configure: services =>
                {
                    services.AddKeyedSingleton<TimeProvider>(AccessStatusFixture.StatusClockKey, statusClockSlot);
                    services.AddKeyedSingleton<TimeProvider>(ShopTrialsV1.DeliverySection, trialClockSlot);
                    services.AddKeyedSingleton<TimeProvider>(CheckoutOrdersV1.Policy, checkoutClockSlot);
                    services.AddKeyedSingleton<TimeProvider>("pending-payment-lease", pendingLeaseClockSlot);
                    ConfigureLicensingServices(services, options, entitlementSlot, leaseClockSlot, trafficSlot, razorpaySlot);
                });

            host = new PooledLicensingHost(
                key,
                api,
                dbSlot,
                clockSlot,
                statusClockSlot,
                trialClockSlot,
                checkoutClockSlot,
                pendingLeaseClockSlot,
                leaseClockSlot,
                entitlementSlot,
                razorpaySlot,
                trafficSlot,
                SnapshotSettings(hostSettings));
            _licensingHosts[key] = host;
            TrimOverflow(_licensingHosts, key, static item => item.Api);
        }

        host.Database.Set(pooledConn);
        host.Clock.Set(clock);
        host.StatusClock.Set(businessClock);
        host.TrialClock.Set(businessClock);
        host.CheckoutClock.Set(options.CheckoutClock ?? clock);
        host.PendingLeaseClock.Set(options.CheckoutClock ?? TimeProvider.System);
        host.LeaseClock.Set((TimeProvider?)options.Transport?.LeaseClock ?? clock);
        host.EntitlementHandler.Set(
            options.UseDelivery && options.Transport is not null ? options.Transport.Bridge(licensing: true) : null);
        host.RazorpayHandler.Set(options.RazorpayHandler);
        host.Traffic.Set(options.Traffic);
        return host;
    }
#pragma warning restore CA2000

    private static void ConfigureLicensingServices(
        IServiceCollection services,
        LicensingHostOptions options,
        SwappableHttpMessageHandler entitlementSlot,
        SwappableTimeProvider leaseClockSlot,
        SwappableTrafficFilter trafficSlot,
        SwappableHttpMessageHandler razorpaySlot)
    {
        if (!options.PublishEntitlements)
        {
            services.AddPreEntitlementPublisher();
        }

        if (options.UseDelivery)
        {
            ConfigureDeliveryShims(services, entitlementSlot, leaseClockSlot, trafficSlot);
        }

        if (options.RazorpayHandler is not null)
        {
            services.AddHttpClient("razorpay-gateway")
                .ConfigurePrimaryHttpMessageHandler(() => razorpaySlot)
                .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        }
    }

    internal PooledMerchantHost AcquireMerchantHost(
        BillingDelegationFixture signing,
        Dictionary<string, string?> settings,
        TimeProvider clock,
        TimeProvider businessClock,
        HttpMessageHandler delegationHandler,
        MerchantHostDelivery delivery)
    {
        var key = BuildKey("mer", settings, delivery.UseDelivery, publishEntitlements: false);
        if (!_merchantHosts.TryGetValue(key, out var host))
        {
            var clockSlot = new SwappableTimeProvider(clock);
            var trialClockSlot = new SwappableTimeProvider(businessClock);
            var leaseClockSlot = new SwappableTimeProvider((TimeProvider?)delivery.Transport?.LeaseClock ?? clock);
#pragma warning disable CA2000 // Keep the transport alive for its consuming client or fixture.
            var delegationSlot = new SwappableHttpMessageHandler();
#pragma warning restore CA2000
#pragma warning disable CA2000 // Keep the transport alive for its consuming client or fixture.
            var entitlementSlot = new SwappableHttpMessageHandler();
#pragma warning restore CA2000
            var trafficSlot = new SwappableTrafficFilter();
            var deliveryGate = new DeliveryWorkerGate();

#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            var api = signing.MerchantApi(
                origin: "https://licensing.test",
                handler: () => delegationSlot,
                configure: services =>
                {
                    services.AddKeyedSingleton<TimeProvider>(ShopTrialsV1.DeliverySection, trialClockSlot);
                    RemoveIdleMerchantWorkers(services);
                    GateDeliveryKeys(services, ShopAffiliationDeliveryV1.Section, deliveryGate);
                    GateDeliveryKeys(services, ShopTrialsV1.DeliverySection, deliveryGate);
                    if (delivery.UseDelivery)
                    {
                        ConfigureDeliveryShims(services, entitlementSlot, leaseClockSlot, trafficSlot);
                    }
                    // Register the unkeyed TimeProvider after keyed clock descriptors so Lamar resolves it as default.
                    services.AddSingleton<TimeProvider>(clockSlot);
                },
                settings: settings);
#pragma warning restore CA2000

            host = new PooledMerchantHost(
                key,
                api,
                clockSlot,
                trialClockSlot,
                leaseClockSlot,
                delegationSlot,
                entitlementSlot,
                trafficSlot,
                deliveryGate);
            _merchantHosts[key] = host;
            TrimOverflow(_merchantHosts, key, static item => item.Api, MaxPooledMerchantHosts);
        }

        host.Clock.Set(clock);
        host.TrialClock.Set(businessClock);
        host.LeaseClock.Set((TimeProvider?)delivery.Transport?.LeaseClock ?? clock);
        host.DelegationHandler.Set(delegationHandler);
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        host.EntitlementHandler.Set(
            delivery.UseDelivery && delivery.Transport is not null ? delivery.Transport.Bridge(licensing: false) : null);
#pragma warning restore CA2000
        host.Traffic.Set(delivery.Traffic);
        host.DeliveryGate.SetActive(true);
        return host;
    }

    internal static void ReleaseMerchantHost(PooledMerchantHost host)
    {
        host.DeliveryGate.SetActive(false);
        host.DelegationHandler.Set(null);
        host.EntitlementHandler.Set(null);
        host.Traffic.Set(null);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var host in _merchantHosts.Values)
        {
            await host.Api.DisposeAsync();
        }

        foreach (var host in _licensingHosts.Values)
        {
            await host.Api.DisposeAsync();
        }

        foreach (var host in _catalogueHosts.Values)
        {
            await host.Api.DisposeAsync();
        }

        _merchantHosts.Clear();
        _licensingHosts.Clear();
        _catalogueHosts.Clear();
    }
}
