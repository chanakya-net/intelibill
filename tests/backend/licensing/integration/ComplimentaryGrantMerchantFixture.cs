using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// The ComplimentaryGrant provider host plus a merchant API whose delegated status reads go to a second licensing host on the
/// same licensing database. Both licensing hosts evaluate with the one fixed lifecycle clock; sessions, delegations
/// and MFA keep their own clocks.
/// </summary>
internal sealed class ComplimentaryGrantMerchantFixture(ComplimentaryGrantFixture provider, AccessStatusFixture.Hosts hosts) : IAsyncDisposable
{
    internal ComplimentaryGrantFixture Provider { get; } = provider;
    internal AccessStatusFixture.Hosts Hosts { get; } = hosts;

    internal static async Task<ComplimentaryGrantMerchantFixture> StartAsync(LicensingPostgreSqlFixture database)
    {
        await database.PrepareMerchantAsync();
        await LicensingPostgreSqlFixture.ExecuteAsync(database.Bootstrap(LicensingPostgreSqlFixture.MerchantDatabase),
            "TRUNCATE public.rate_limit_buckets");
        var provider = await ComplimentaryGrantFixture.StartAsync(database);
        var signing = new BillingDelegationFixture(database, provider.Provider.Runtime.Database!);
        signing.Clock.Now = BillingAccountsFixture.WholeSecondNow();
        var licensing = BillingAccountsFixture.LicensingApi(signing, configure: services =>
            services.AddKeyedSingleton<TimeProvider>(AccessStatusFixture.StatusClockKey, provider.Lifecycle));
        var merchant = signing.MerchantApi(handler: () => licensing.Server.CreateHandler(),
            configure: services => services.AddSingleton<TimeProvider>(signing.Clock));
        return new(provider, new AccessStatusFixture.Hosts(signing, licensing, merchant, provider.Lifecycle, database));
    }

    public async ValueTask DisposeAsync()
    {
        await Hosts.DisposeAsync();
        await Provider.DisposeAsync();
    }
}
