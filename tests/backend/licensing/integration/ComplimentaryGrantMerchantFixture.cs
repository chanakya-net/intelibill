using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// The ComplimentaryGrant provider host plus a merchant API whose delegated status reads go to a second licensing host on the
/// same licensing database. Both licensing hosts evaluate with the one fixed lifecycle clock; sessions, delegations
/// and MFA keep their own clocks.
/// </summary>
internal sealed class ComplimentaryGrantMerchantFixture(
    ComplimentaryGrantFixture provider,
    AccessStatusFixture.Hosts hosts,
    LicensingSlotLease slot,
    bool ownsSlot) : IAsyncDisposable
{
    internal ComplimentaryGrantFixture Provider { get; } = provider;
    internal AccessStatusFixture.Hosts Hosts { get; } = hosts;

    internal static async Task<ComplimentaryGrantMerchantFixture> StartAsync(
        LicensingPostgreSqlFixture database,
        LicensingSlotLease? slot = null)
    {
        var ownsSlot = slot is null;
        var leasedSlot = slot ?? await database.AcquireSlotAsync();
        ComplimentaryGrantFixture? provider = null;
        AccessStatusFixture.Hosts? hosts = null;
        try
        {
            await database.PrepareMerchantAsync(leasedSlot);
            await LicensingPostgreSqlFixture.ExecuteAsync(
                database.Bootstrap(LicensingPostgreSqlFixture.MerchantDatabase, leasedSlot),
                "TRUNCATE public.rate_limit_buckets");
            provider = await ComplimentaryGrantFixture.StartAsync(database, slot: leasedSlot);
            var signing = new BillingDelegationFixture(database, provider.Provider.Runtime.Database!, leasedSlot);
            signing.Clock.Now = BillingAccountsFixture.WholeSecondNow();
            if (leasedSlot.CanUseHostPool)
            {
                var settings = signing.LicensingSettings();
                settings.TryAdd("Payments:ReconcileInBackground", "false");
                var hostPool = leasedSlot.HostPool;
                var pooledLicensing = hostPool.AcquireLicensingHost(
                    signing.Runtime,
                    settings,
                    signing.Clock,
                    provider.Lifecycle,
                    checkoutClock: null,
                    useDelivery: false,
                    publishEntitlements: true,
                    transport: null,
                    traffic: null);
                var pooledMerchant = hostPool.AcquireMerchantHost(
                    signing,
                    new Dictionary<string, string?>(),
                    signing.Clock,
                    provider.Lifecycle,
                    pooledLicensing.Api.Server.CreateHandler(),
                    useDelivery: false,
                    transport: null,
                    traffic: null);
                hosts = new AccessStatusFixture.Hosts(
                    signing,
                    pooledLicensing.Api,
                    pooledMerchant.Api,
                    provider.Lifecycle,
                    database,
                    Slot: leasedSlot,
                    OwnsSlot: false,
                    OwnsLicensing: false,
                    OwnsMerchant: false,
                    OnDispose: async () =>
                    {
                        LicensingClassHostPool.ReleaseMerchantHost(pooledMerchant);
                        await hostPool.ReleaseLicensingHostAsync(pooledLicensing);
                    });
                return new(provider, hosts, leasedSlot, ownsSlot);
            }

            var licensing = BillingAccountsFixture.LicensingApi(
                signing,
                configure: services => services.AddKeyedSingleton<TimeProvider>(AccessStatusFixture.StatusClockKey, provider.Lifecycle));
            var merchant = signing.MerchantApi(
                handler: () => licensing.Server.CreateHandler(),
                configure: services => services.AddSingleton<TimeProvider>(signing.Clock));
            hosts = new AccessStatusFixture.Hosts(signing, licensing, merchant, provider.Lifecycle, database, Slot: leasedSlot);
            return new(provider, hosts, leasedSlot, ownsSlot);
        }
        catch
        {
            if (hosts is not null)
            {
                await hosts.DisposeAsync();
            }

            if (provider is not null)
            {
                await provider.DisposeAsync();
            }

            if (ownsSlot)
            {
                leasedSlot.Dispose();
            }

            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Hosts.DisposeAsync();
            await Provider.DisposeAsync();
        }
        finally
        {
            if (ownsSlot)
            {
                slot.Dispose();
            }
        }
    }
}
