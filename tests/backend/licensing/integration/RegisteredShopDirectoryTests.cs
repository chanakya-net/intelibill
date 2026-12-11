using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class RegisteredShopDirectoryTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    private static readonly string[] ExpectedNames = ["Sunrise", "Sunrise Central"];
    private const string Lookup = "/api/admin/lookups/registered-shops";

    [Fact]
    public async Task DirectoryReadFinishingAfterTheAccessDeadlineReturnsNoRows()
    {
        await using var fixture = await CatalogueAdminFixture.StartAsync(database);
        using var owner = await fixture.SignInOwnerAsync();
        var seed = await fixture.EnrollOperatorAsync(owner);
        await fixture.GrantAsync(AuditHistoryTests.Invitee, "shop-registrations.read");
        using var reader = await fixture.SignInOperatorAsync(seed);
        await using var gate = new NpgsqlConnection(fixture.Superuser.ConnectionString);
        await gate.OpenAsync();
        await using var transaction = await gate.BeginTransactionAsync();
        await using var fence = new NpgsqlCommand("LOCK TABLE public.registered_shops IN ACCESS EXCLUSIVE MODE", gate, transaction);
        await fence.ExecuteNonQueryAsync();
        await using var monitor = new NpgsqlConnection(fixture.Superuser.ConnectionString);
        await monitor.OpenAsync();
        var search = SearchAsync(reader);
        await AccessStatusTests.WaitForStatusLocksAsync(monitor, "%registered_shops%", search);
        fixture.Clock.Advance(TimeSpan.FromHours(1));
        await transaction.CommitAsync();
        using var result = await search;
        Assert.Equal(HttpStatusCode.Unauthorized, result.StatusCode);
        Assert.DoesNotContain("items", await result.Content.ReadAsStringAsync());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task OutageDuplicatesReverseDeliveryAndLiveOnboardingPermission()
#pragma warning restore CA1506
    {
        await using var f = await EntitlementDeliveryFixture.StartAsync(database, merchantServices: _ => { });
        var person = await AccessStatusFixture.SignInAsync(f.Hosts);
        using var merchant = person.Client;
        Assert.Empty(await merchant.GetFromJsonAsync<JsonElement[]>("/api/shops/me") ?? []);
        var catalogue = f.Trial.Catalogue;
        await catalogue.GrantAsync(AuditHistoryTests.Invitee, "shop-registrations.read");
        using var reader = await catalogue.SignInOperatorAsync(f.Trial.CatalogueManagerSeed!);
        using var first = await SearchAsync(reader);
        first.EnsureSuccessStatusCode();
        Assert.Empty((await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());

        // Interrupt the database behind the real receiving API while both shops are created and one is renamed.
        await database.SetConnectionsAsync(f.Hosts.Fixture.Runtime.Database!, allowed: false);
        Guid firstShop;
        Guid secondShop;
        try
        {
            firstShop = await CreateAsync(merchant, "Sunrise");
            secondShop = await CreateAsync(merchant, "Sunrise");
            using var update = await merchant.PutAsJsonAsync($"/api/shops/{firstShop:D}", Profile("Sunrise Central"));
            update.EnsureSuccessStatusCode();
            using var unchanged = await merchant.PutAsJsonAsync($"/api/shops/{firstShop:D}", Profile("Sunrise Central"));
            unchanged.EnsureSuccessStatusCode();
            Assert.True(await DeliverAsync(f));
            var mine = await merchant.GetFromJsonAsync<JsonElement[]>("/api/shops/me");
            Assert.All(mine!, row => Assert.Equal("Pending", row.GetProperty("registrationStatus").GetString()));
            Assert.Equal(2, mine!.Select(row => row.GetProperty("shopReference").GetString()).Distinct().Count());
        }
        finally
        {
            await database.SetConnectionsAsync(f.Hosts.Fixture.Runtime.Database!, allowed: true);
        }

        var bytes = (byte[])(await f.MerchantScalarAsync($"""
            SELECT payload FROM shop_registration_outbox WHERE shop_id = '{firstShop:D}' AND revision = 2
            """))!;
        await AssertReplayAsync(f, bytes);
        f.Transport.LeaseClock.Now += TimeSpan.FromMinutes(2);
        for (var i = 0; i < 3; i++)
        {
            Assert.True(await DeliverAsync(f));
        }

        var synced = await merchant.GetFromJsonAsync<JsonElement[]>("/api/shops/me");
        Assert.All(synced!, row => Assert.Equal("Acknowledged", row.GetProperty("registrationStatus").GetString()));
        using var response = await SearchAsync(reader, "sunrise");
        response.EnsureSuccessStatusCode();
        var rows = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(new[] { secondShop, firstShop }, rows.Select(row => row.GetProperty("shopId").GetGuid()));
        Assert.Equal(ExpectedNames, rows.Select(row => row.GetProperty("name").GetString()));
        Assert.Equal(0L, await f.SourceScalarAsync("SELECT count(*) FROM current_shop_affiliations"));
        Assert.Equal(0L, await f.SourceScalarAsync("SELECT count(*) FROM trial_history"));
        Assert.Equal(3L, await f.SourceScalarAsync("SELECT count(*) FROM shop_registration_inbox"));
        Assert.Equal(2L, await f.SourceScalarAsync("SELECT revision FROM shop_directory_cursor"));
        await catalogue.GrantAsync(AuditHistoryTests.Invitee, "billing");
        using var revoked = await SearchAsync(reader);
        Assert.True(revoked.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HealthyCommitToSelectable()
#pragma warning restore CA1506
    {
        await using var f = await EntitlementDeliveryFixture.StartAsync(database, liveDelivery: true,
            merchantExtras: new Dictionary<string, string?> { ["MerchantDeliveryPolling:Interval"] = "00:00:03" },
            merchantServices: services => services.AddKeyedSingleton(
                Intelibill.Shared.Web.Delivery.LeasedHttpDeliveryPump.LeaseClockKey, TimeProvider.System));
        var person = await AccessStatusFixture.SignInAsync(f.Hosts);
        using var merchant = person.Client;
        var catalogue = f.Trial.Catalogue;
        await catalogue.GrantAsync(AuditHistoryTests.Invitee, "shop-registrations.read");
        using var reader = await catalogue.SignInOperatorAsync(f.Trial.CatalogueManagerSeed!);
        var starts = new Dictionary<Guid, long>();
        var latencies = new Dictionary<Guid, double>();
        for (var i = 0; i < 30; i++)
        {
            var start = Stopwatch.GetTimestamp();
            starts.Add(await CreateAsync(merchant, $"Healthy {i:D2}"), start);
        }
        while (latencies.Count < starts.Count)
        {
            string? after = null;
            do
            {
                using var page = await SearchAsync(reader, "Healthy", after);
                page.EnsureSuccessStatusCode();
                var body = await page.Content.ReadFromJsonAsync<JsonElement>();
                after = body.GetProperty("nextCursor").GetString();
                foreach (var row in body.GetProperty("items").EnumerateArray())
                {
                    var id = row.GetProperty("shopId").GetGuid();
                    latencies.TryAdd(id, Stopwatch.GetElapsedTime(starts[id]).TotalMilliseconds);
                }
                if (after is not null)
                {
                    using var invalid = await SearchAsync(reader, "Other", after);
                    Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                }
            } while (after is not null);
            Assert.True(Stopwatch.GetElapsedTime(starts.Values.First()) < TimeSpan.FromSeconds(60));
            if (latencies.Count < starts.Count)
            {
                await Task.Delay(100);
            }
        }
        var times = latencies.Values.Order().ToArray();
        output.WriteLine(FormattableString.Invariant(
            $"Create request to provider selection: n={times.Length} p95={times[28]:F0} ms max={times[^1]:F0} ms."));
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task RollbackLostRescopeReplyAndWorkerRestartRetainExactlyTheCommittedRecord()
#pragma warning restore CA1506
    {
        await using var f = await EntitlementDeliveryFixture.StartAsync(database, merchantServices: _ => { });
        var owner = await AccessStatusFixture.SignInAsync(f.Hosts);
        using var merchant = owner.Client;
        const string rejected = "Rolled back shop";
        await LicensingPostgreSqlFixture.ExecuteAsync(f.MerchantDb, """
            ALTER TABLE shop_registration_outbox ADD CONSTRAINT fixture_reject_snapshot
            CHECK ((convert_from(payload,'UTF8')::jsonb ->> 'name') <> 'Rolled back shop')
            """);
        using (var rolledBack = await merchant.PostAsJsonAsync("/api/shops", Profile(rejected)))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, rolledBack.StatusCode);
        }

        Assert.Equal(0L, await f.MerchantScalarAsync("SELECT count(*) FROM shops WHERE name = 'Rolled back shop'"));
        Assert.Equal(0L, await f.MerchantScalarAsync("""
            SELECT count(*) FROM shop_registration_outbox WHERE convert_from(payload,'UTF8')::jsonb ->> 'name' = 'Rolled back shop'
            """));

        var name = $"Lost reply {Guid.NewGuid():N}";
        using (var ignored = await merchant.PostAsJsonAsync("/api/shops", Profile(name)))
        {
            ignored.EnsureSuccessStatusCode();
        }
        // The first response (including the rescoped token) is gone. Recover by authenticating again.
        merchant.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            await BillingDelegationTests.LoginAsync(merchant, owner.Email));
        var mine = Assert.Single((await merchant.GetFromJsonAsync<JsonElement[]>("/api/shops/me"))!);
        var shop = mine.GetProperty("shopId").GetGuid();
        using var stopped = new CancellationTokenSource();
        f.Transport.AfterCommit = (request, response, _) =>
        {
            if (request.RequestUri!.AbsolutePath == ShopRegistrationV1.Path && response.IsSuccessStatusCode)
            {
                stopped.Cancel();
            }

            return Task.CompletedTask;
        };
        await using (var first = f.Hosts.Merchant.Services.CreateAsyncScope())
        {
            var worker = first.ServiceProvider.GetRequiredService<ShopRegistrationDelivery>();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.DeliverOneAsync(stopped.Token));
        }
        Assert.Equal(1L, await f.SourceScalarAsync($"SELECT count(*) FROM registered_shops WHERE shop_id='{shop:D}'"));
        Assert.Equal(1L, await f.MerchantScalarAsync($"""
            SELECT count(*) FROM shop_registration_outbox WHERE shop_id='{shop:D}' AND lease IS NOT NULL
            """));
        f.Transport.AfterCommit = null;
        f.Transport.LeaseClock.Now += TimeSpan.FromSeconds(31);
        Assert.True(await DeliverAsync(f));
        Assert.Equal(1L, await f.SourceScalarAsync($"SELECT count(*) FROM shop_registration_inbox WHERE shop_id='{shop:D}'"));
        var synced = Assert.Single((await merchant.GetFromJsonAsync<JsonElement[]>("/api/shops/me"))!);
        Assert.Equal("Acknowledged", synced.GetProperty("registrationStatus").GetString());
    }

    private static async Task AssertReplayAsync(EntitlementDeliveryFixture f, byte[] bytes)
    {
        var snapshot = JsonSerializer.Deserialize<ShopRegistrationV1>(bytes, EntitlementSnapshotsV1.Json)!;
        const string path = ShopRegistrationV1.Path;
        foreach (var signed in new[] { false, true, true })
        {
            using var request = await f.Transport.SignedAsync(bytes, f.AuthClock, merchant: true, path: path,
                purpose: signed ? SignedServiceAssertion.ShopRegistrations : SignedServiceAssertion.MerchantEvents);
            using var response = await f.LicensingApi.SendAsync(request);
            Assert.Equal(signed ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, response.StatusCode);
            if (signed)
            {
                Assert.Equal(SignedServiceAssertion.Digest(bytes),
                    (await response.Content.ReadFromJsonAsync<ShopRegistrationReceiptV1>())!.Digest);
            }
        }

        foreach (var conflict in new[] { snapshot with { Name = "Other" }, snapshot with { EventId = Guid.NewGuid() } })
        {
            var changed = JsonSerializer.SerializeToUtf8Bytes(conflict, EntitlementSnapshotsV1.Json);
            using var request = await f.Transport.SignedAsync(changed, f.AuthClock, merchant: true, path: path,
                purpose: SignedServiceAssertion.ShopRegistrations);
            using var response = await f.LicensingApi.SendAsync(request);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }
        Assert.Equal(2L, await f.SourceScalarAsync("SELECT count(*) FROM shop_registration_conflicts"));
    }

    private static async Task<Guid> CreateAsync(HttpClient client, string name)
    {
        using var response = await client.PostAsJsonAsync("/api/shops", Profile(name));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var scope = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", scope.GetProperty("accessToken").GetString());
        return scope.GetProperty("activeShopId").GetGuid();
    }

    private static object Profile(string name) =>
        new { name, address = "Test road", city = "Bengaluru", state = "Karnataka", pincode = "560001" };

    private static async Task<bool> DeliverAsync(EntitlementDeliveryFixture f)
    {
        await using var scope = f.Hosts.Merchant.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ShopRegistrationDelivery>().DeliverOneAsync(CancellationToken.None);
    }

    private static async Task<HttpResponseMessage> SearchAsync(SessionRefreshCookieBrowser reader, string? query = null,
        string? after = null) =>
        await reader.SendAsync(HttpMethod.Post, Lookup, new { query, after }, await CatalogueAdminFixture.ProofAsync(reader));
}
