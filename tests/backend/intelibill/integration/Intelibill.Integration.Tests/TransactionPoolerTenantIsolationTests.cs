using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace Intelibill.Integration.Tests;

/// <summary>
/// The whole API behind a transaction-mode pooler with a single server connection: every statement of every request
/// runs on the same PostgreSQL session, so any tenant context left on a session reaches the next request. The class
/// takes its database from the collection fixture like every other class and adds only the pooler container.
/// </summary>
[Collection("Integration Tests")]
public sealed class TransactionPoolerTenantIsolationTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private const int Workers = 6;
    private const int Rounds = 20;
    private TransactionPooler _pooler = null!;
    private ApiWebApplicationFactory _factory = null!;

    public async ValueTask InitializeAsync()
    {
        await SharedPostgres.StartAsync();
        _pooler = await TransactionPooler.StartAsync(
            SharedPostgres.Container.IpAddress,
            RestrictedRuntimeRole.Name,
            RestrictedRuntimeRole.Password,
            serverConnections: 1);
        _factory = new ApiWebApplicationFactory(fixture) { RuntimePooler = (_pooler.Host, _pooler.MappedPort) };
        await _factory.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _factory.Dispose();
        await _pooler.DisposeAsync();
    }

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task ConcurrentRequestsFromTwoShopsNeverSeeEachOthersItemsBehindATransactionPooler()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
        var first = await Tenant.CreateAsync(client, "pooled-first");
        var second = await Tenant.CreateAsync(client, "pooled-second");
        var failures = new ConcurrentQueue<string>();

        await Task.WhenAll(Enumerable.Range(0, Workers).SelectMany(worker => new[]
        {
            Task.Run(() => first.ReadAndWriteAsync(client, second, worker, failures)),
            Task.Run(() => second.ReadAndWriteAsync(client, first, worker, failures)),
        }));

        Assert.Empty(failures);
        // Every write landed in the shop that made it, checked as the owner so no policy filters the count.
        Assert.Equal((first.Created, 0), await CountItemsAsync(first, second));
        Assert.Equal((second.Created, 0), await CountItemsAsync(second, first));
    }

    private async Task<(int Own, int Foreign)> CountItemsAsync(Tenant tenant, Tenant other)
    {
        await using var connection = new NpgsqlConnection(_factory.MigratorConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            select count(*) filter (where name like @own)::int, count(*) filter (where name like @foreign)::int
            from items where shop_id = @shop
            """,
            connection);
        command.Parameters.AddWithValue("shop", tenant.ShopId);
        command.Parameters.AddWithValue("own", tenant.Tag + "%");
        command.Parameters.AddWithValue("foreign", other.Tag + "%");
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetInt32(0), reader.GetInt32(1));
    }

    private sealed class Tenant(Guid shopId, string tag, string token)
    {
        private int _created;

        public int Created => _created;

        public static async Task<Tenant> CreateAsync(HttpClient client, string tag)
        {
            var (shop, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, tag);
            var tenant = new Tenant(shop, tag + "-" + Guid.NewGuid().ToString("N"), token);
            await tenant.CreateItemAsync(client);
            return tenant;
        }

        public async Task ReadAndWriteAsync(HttpClient client, Tenant other, int worker, ConcurrentQueue<string> failures)
        {
            for (var round = 0; round < Rounds; round++)
            {
                try
                {
                    var listed = await ListAsync(client);
                    if (!listed.Contains(tag, StringComparison.Ordinal))
                    {
                        failures.Enqueue($"{tag} worker {worker} round {round}: its own items were missing.");
                    }

                    if (listed.Contains(other.Tag, StringComparison.Ordinal))
                    {
                        failures.Enqueue($"{tag} worker {worker} round {round}: it read the other shop's items.");
                    }

                    if (round % 4 == 0)
                    {
                        await CreateItemAsync(client);
                    }
                }
                catch (HttpRequestException refused)
                {
                    // A request that ran under another request's shop is refused instead of answered.
                    failures.Enqueue($"{tag} worker {worker} round {round}: refused with {refused.StatusCode}.");
                }
            }
        }

        public Guid ShopId => shopId;

        public string Tag => tag;

        private async Task CreateItemAsync(HttpClient client)
        {
            await TenantRowLevelSecurityTests.CreateItemAsync(client, token, $"{tag} item {Guid.NewGuid():N}");
            Interlocked.Increment(ref _created);
        }

        private async Task<string> ListAsync(HttpClient client)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/items");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }
    }
}
