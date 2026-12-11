using System.Collections.Concurrent;
using Intelibill.Shared.Web.Delivery;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class LiveDeliveryFixtureTests(LicensingPostgreSqlFixture database)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task LiveDeliveryWorkersStopBeforeTheTrialDatabaseIsDropped()
    {
        var stopped = new ConcurrentBag<string>();
        var fixture = await EntitlementDeliveryFixture.StartAsync(database, liveDelivery: true);
        var trialDatabase = fixture.Trial.Catalogue.Runtime.Database!;

        CancellationTokenRegistration[] observers =
        [
            ObserveStop(fixture.Trial.Catalogue.Api.Services, "catalogue"),
            ObserveStop(fixture.Hosts.Licensing.Services, "licensing"),
            ObserveStop(fixture.Hosts.Merchant.Services, "merchant"),
        ];
        await fixture.DisposeAsync();

        // Disposing a registration waits for a callback that another thread is still running.
        foreach (var observer in observers)
        {
            await observer.DisposeAsync();
        }

        Assert.False(TrialDatabaseExists());
        Assert.Equal(["catalogue", "licensing", "merchant"], stopped.Order());

        CancellationTokenRegistration ObserveStop(IServiceProvider services, string name)
        {
            var worker = Assert.Single(services.GetServices<IHostedService>().OfType<LeasedHttpDeliveryWorker>());
            var lifetime = services.GetRequiredService<IHostApplicationLifetime>();
            return lifetime.ApplicationStopped.Register(() =>
            {
                if (worker.ExecuteTask is { IsCompleted: true } && TrialDatabaseExists())
                {
                    stopped.Add(name);
                }
            });
        }

        // Each reader opens its own connection: two hosts can report "stopped" at the same moment, and a
        // shared connection then refuses the second query, which silently drops that host from the list.
        bool TrialDatabaseExists()
        {
            using var connection = new NpgsqlConnection(database.Bootstrap().ConnectionString);
            connection.Open();
            using var exists = new NpgsqlCommand("SELECT EXISTS (SELECT FROM pg_database WHERE datname = $1)", connection);
            exists.Parameters.AddWithValue(trialDatabase);
            return exists.ExecuteScalar() is true;
        }
    }
}
