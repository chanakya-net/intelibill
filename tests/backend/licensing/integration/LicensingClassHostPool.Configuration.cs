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

internal sealed partial class LicensingClassHostPool
{
    internal static string BuildPooledLicensingConnectionString(
        NpgsqlConnectionStringBuilder runtime,
        int maxPoolSize,
        int maxAutoPrepare = LicensingDatabaseOptions.DefaultMaxAutoPrepare)
    {
        TrackedPoolSizes.TryAdd(maxPoolSize, 0);
        return new NpgsqlConnectionStringBuilder(runtime.ConnectionString)
        {
            Pooling = true,
            MaxPoolSize = maxPoolSize,
            MaxAutoPrepare = maxAutoPrepare,
            Timeout = 30,
            CommandTimeout = 30,
        }.ConnectionString;
    }

    private static void ConfigureDeliveryShims(
        IServiceCollection services,
        SwappableHttpMessageHandler entitlementSlot,
        SwappableTimeProvider leaseClockSlot,
        SwappableTrafficFilter trafficSlot)
    {
        var worker = services.SingleOrDefault(service => service.ServiceType == typeof(IHostedService)
            && service.ImplementationType == typeof(LeasedHttpDeliveryWorker));
        if (worker is not null)
        {
            services.Remove(worker);
        }

        EntitlementDeliveryFixture.DisableRegistrationWorker(services);
        services.AddKeyedSingleton<TimeProvider>(LeasedHttpDeliveryPump.LeaseClockKey, leaseClockSlot);

        services.AddHttpClient(LeasedHttpDeliveryPump.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => entitlementSlot)
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        services.AddSingleton<IStartupFilter>(trafficSlot);
    }

    private static string BuildKey(
        string prefix,
        IReadOnlyDictionary<string, string?> settings,
        bool useDelivery,
        bool publishEntitlements)
    {
        var builder = new StringBuilder(prefix)
            .Append('|').Append(useDelivery)
            .Append('|').Append(publishEntitlements);
        foreach (var pair in settings.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            if (pair.Key.StartsWith("LicensingDatabase:", StringComparison.Ordinal)
                && pair.Key != "LicensingDatabase:MaxPoolSize"
                && pair.Key != "LicensingDatabase:MaxAutoPrepare")
            {
                continue;
            }

            if (pair.Key == "AdminFixtures:AdminId")
            {
                continue;
            }

            builder.Append('\n').Append(pair.Key).Append('=').Append(pair.Value);
        }

        return builder.ToString();
    }

    internal ValueTask ReleaseCatalogueHostAsync(PooledCatalogueHost host)
    {
        host.Traffic.Set(null);
        host.EntitlementHandler.Set(null);
        host.RazorpayHandler.Set(null);
        if (WasConfigurationMutated(host.Api, host.InitialSettings))
        {
            _catalogueHosts.Remove(host.Key);
            return host.Api.DisposeAsync();
        }
        return ValueTask.CompletedTask;
    }

    internal ValueTask ReleaseLicensingHostAsync(PooledLicensingHost host)
    {
        host.Traffic.Set(null);
        host.EntitlementHandler.Set(null);
        host.RazorpayHandler.Set(null);
        if (WasConfigurationMutated(host.Api, host.InitialSettings))
        {
            _licensingHosts.Remove(host.Key);
            return host.Api.DisposeAsync();
        }
        return ValueTask.CompletedTask;
    }

    private static void RemoveIdleMerchantWorkers(IServiceCollection services)
    {
        var idleWorkers = services
            .Where(service => service.ServiceType == typeof(IHostedService)
                && (service.ImplementationType == typeof(LeasedHttpDeliveryWorker)
                    || service.ImplementationType?.Name is "RealtimeRevocationWorker"
                        or "RateLimitBucketCleanupWorker"
                        or "PendingInvitationUserCleanupWorker"
                        or "BillingChangeHintListener"
                        or "ShopRegistrationWorker"))
            .ToArray();
        foreach (var worker in idleWorkers)
        {
            services.Remove(worker);
        }
    }

    private static void GateDeliveryKeys(IServiceCollection services, string section, DeliveryWorkerGate gate)
    {
        var existing = services.LastOrDefault(service =>
            service.IsKeyedService
            && Equals(service.ServiceKey, section)
            && service.ServiceType == typeof(IMerchantBillingSigningKeys));
        if (existing?.KeyedImplementationFactory is not { } factory)
        {
            return;
        }

        services.Remove(existing);
        services.AddKeyedSingleton<IMerchantBillingSigningKeys>(
            section,
            (provider, key) => new GatedMerchantSigningKeys((IMerchantBillingSigningKeys)factory(provider, key), gate));
    }

    private static void TrimOverflow<THost>(
        Dictionary<string, THost> pool,
        string keepKey,
        Func<THost, IDisposable> getDisposable,
        int limit = MaxPooledHostsPerKind)
    {
        while (pool.Count > limit)
        {
            var victim = pool.Keys.First(candidate => !string.Equals(candidate, keepKey, StringComparison.Ordinal));
            var host = pool[victim];
            pool.Remove(victim);
            getDisposable(host).Dispose();
        }
    }

    private static Dictionary<string, string?> SnapshotSettings(IReadOnlyDictionary<string, string?> settings) =>
        new(settings, StringComparer.Ordinal);

    private static bool WasConfigurationMutated(LicensingApiFactory api, Dictionary<string, string?> initial)
    {
        var config = api.Services.GetRequiredService<IConfiguration>();
        foreach (var (key, expected) in initial)
        {
            if (!string.Equals(config[key], expected, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    internal sealed record PooledCatalogueHost(
        string Key,
        LicensingApiFactory Api,
        SwappableLicensingDatabase Database,
        SwappableTimeProvider Clock,
        SwappableTimeProvider StatusClock,
        SwappableTimeProvider CheckoutClock,
        SwappableTimeProvider PendingLeaseClock,
        SwappableTimeProvider LeaseClock,
        SwappableAdminMailer Mailer,
        SwappableHttpMessageHandler EntitlementHandler,
        SwappableHttpMessageHandler RazorpayHandler,
        SwappableTrafficFilter Traffic,
        Dictionary<string, string?> InitialSettings);

    internal sealed record PooledLicensingHost(
        string Key,
        LicensingApiFactory Api,
        SwappableLicensingDatabase Database,
        SwappableTimeProvider Clock,
        SwappableTimeProvider StatusClock,
        SwappableTimeProvider TrialClock,
        SwappableTimeProvider CheckoutClock,
        SwappableTimeProvider PendingLeaseClock,
        SwappableTimeProvider LeaseClock,
        SwappableHttpMessageHandler EntitlementHandler,
        SwappableHttpMessageHandler RazorpayHandler,
        SwappableTrafficFilter Traffic,
        Dictionary<string, string?> InitialSettings);

    internal sealed record PooledMerchantHost(
        string Key,
        MerchantStartupProbeFactory Api,
        SwappableTimeProvider Clock,
        SwappableTimeProvider TrialClock,
        SwappableTimeProvider LeaseClock,
        SwappableHttpMessageHandler DelegationHandler,
        SwappableHttpMessageHandler EntitlementHandler,
        SwappableTrafficFilter Traffic,
        DeliveryWorkerGate DeliveryGate);
}
