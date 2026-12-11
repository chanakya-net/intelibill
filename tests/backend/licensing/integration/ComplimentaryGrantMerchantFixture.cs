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
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            provider = await ComplimentaryGrantFixture.StartAsync(database, slot: leasedSlot);
#pragma warning restore CA2000
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            var signing = new BillingDelegationFixture(database, provider.Provider.Runtime.Database!, leasedSlot);
#pragma warning restore CA2000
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
                    new LicensingHostOptions(PublishEntitlements: true));
                var pooledMerchant = hostPool.AcquireMerchantHost(
                    signing,
                    [],
                    signing.Clock,
                    provider.Lifecycle,
                    pooledLicensing.Api.Server.CreateHandler(),
                    new MerchantHostDelivery());
#pragma warning disable CA2000 // The host must survive setup and remain available to the fixture.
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
#pragma warning restore CA2000
                return new(provider, hosts, leasedSlot, ownsSlot);
            }

#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            var licensing = BillingAccountsFixture.LicensingApi(
                signing,
                configure: services => services.AddKeyedSingleton<TimeProvider>(AccessStatusFixture.StatusClockKey, provider.Lifecycle));
#pragma warning restore CA2000
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            var merchant = signing.MerchantApi(
                handler: () => licensing.Server.CreateHandler(),
                configure: services => services.AddSingleton<TimeProvider>(signing.Clock));
#pragma warning restore CA2000
#pragma warning disable CA2000 // The host must survive setup and remain available to the fixture.
            hosts = new AccessStatusFixture.Hosts(signing, licensing, merchant, provider.Lifecycle, database, Slot: leasedSlot);
#pragma warning restore CA2000
            return new(provider, hosts, leasedSlot, ownsSlot);
        }
        catch
        {
            await DisposeFailedStartupAsync(ownsSlot, leasedSlot, provider, hosts);
            throw;
        }
    }

    private static async Task DisposeFailedStartupAsync(
        bool ownsSlot,
        LicensingSlotLease leasedSlot,
        ComplimentaryGrantFixture? provider,
        AccessStatusFixture.Hosts? hosts)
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
