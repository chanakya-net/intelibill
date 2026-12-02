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
        await using var connection = new NpgsqlConnection(database.Bootstrap().ConnectionString);
        await connection.OpenAsync();
        await using var exists = new NpgsqlCommand("SELECT EXISTS (SELECT FROM pg_database WHERE datname = $1)", connection);
        var stopped = new List<string>();
        var fixture = await EntitlementDeliveryFixture.StartAsync(database, liveDelivery: true);
        exists.Parameters.AddWithValue(fixture.Trial.Catalogue.Runtime.Database!);

        using var catalogue = ObserveStop(fixture.Trial.Catalogue.Api.Services, "catalogue");
        using var licensing = ObserveStop(fixture.Hosts.Licensing.Services, "licensing");
        using var merchant = ObserveStop(fixture.Hosts.Merchant.Services, "merchant");
        await fixture.DisposeAsync();

        Assert.False((bool)(await exists.ExecuteScalarAsync())!);
        Assert.Equal(["catalogue", "licensing", "merchant"], stopped.Order());

        CancellationTokenRegistration ObserveStop(IServiceProvider services, string name)
        {
            var worker = Assert.Single(services.GetServices<IHostedService>().OfType<LeasedHttpDeliveryWorker>());
            var lifetime = services.GetRequiredService<IHostApplicationLifetime>();
            return lifetime.ApplicationStopped.Register(() =>
            {
                if (worker.ExecuteTask is { IsCompleted: true } && exists.ExecuteScalar() is true)
                    stopped.Add(name);
            });
        }
    }
}
