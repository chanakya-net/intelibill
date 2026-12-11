using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
[Collection("Integration Tests")]
public sealed class ShopGstFilingProfileTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
#pragma warning restore CA1506
{
    private const string Password = "Pass123!Aa";
    private const string ValidKarnatakaGstin = "29AAPFU0939F1ZR";

    private readonly TestClock _clock = new(EntitlementSnapshotsV1.Instant(TimeProvider.System));
    private readonly ApiWebApplicationFactory _factory = new(fixture);

    public ValueTask InitializeAsync() => _factory.InitializeAsync();
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private HttpClient CreateClient(ApiWebApplicationFactory? host = null) =>
        (host ?? _factory).CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

    private ApplicationDbContext CreateDbContext(string? connectionString = null) => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(connectionString ?? _factory.MigratorConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options);

    private static async Task<(Guid ShopId, string Token, string Email)> CreateRegularShopAsync(HttpClient client, string prefix)
    {
        var email = $"gst-profile-{prefix}-{Guid.NewGuid():N}@fixture.test";
        using var enrolled = await client.EnrollAsync(new
        {
            email,
            password = Password,
            firstName = "Asha",
            lastName = "Rao",
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
        });
        enrolled.EnsureSuccessStatusCode();
        var auth = await enrolled.Content.ReadFromJsonAsync<JsonElement>();

        using var createShop = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        createShop.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("accessToken").GetString());
        createShop.Content = JsonContent.Create(new
        {
            name = $"Shop {prefix}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
            gstNumber = ValidKarnatakaGstin,
            taxProfile = new
            {
                legalName = $"Shop {prefix} Pvt Ltd",
                stateCode = "29",
                taxRegime = "Regular",
                invoiceSeriesCode = "A",
                eInvoiceStatus = "BelowThreshold",
            },
        });
        using var created = await client.SendAsync(createShop);
        created.EnsureSuccessStatusCode();
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("activeShopId").GetGuid(), body.GetProperty("accessToken").GetString()!, email);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task OwnerDeclaresAndReads_ManagerReadsOnly_StaffForbidden()
#pragma warning restore CA1506
    {
        using var client = CreateClient();
        var (shopId, ownerToken, email) = await CreateRegularShopAsync(client, "roles");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var today = BusinessDates.Today;
        var quarterStart = new DateOnly(today.Year, ((today.Month - 1) / 3) * 3 + 1, 1);

        using var put = await client.PutAsJsonAsync(
            $"/api/shops/{shopId}/gst-filing-profile",
            new
            {
                effectiveFrom = quarterStart,
                filingFrequency = "Quarterly",
                turnoverBand = "UpToFiveCrore",
                registrationDate = quarterStart.AddMonths(-6),
                expectedRevision = 0,
                reason = "Opted into QRMP for this quarter",
            });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var declared = await put.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, declared.GetProperty("latestRevision").GetInt32());
        Assert.Equal("Quarterly", declared.GetProperty("inForceToday").GetProperty("filingFrequency").GetString());

        using var get = await client.GetAsync($"/api/shops/{shopId}/gst-filing-profile");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var loaded = await get.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, loaded.GetProperty("latestRevision").GetInt32());
        Assert.Equal("Asha Rao", loaded.GetProperty("inForceToday").GetProperty("declaredBy").GetString());
        Assert.Single(loaded.GetProperty("revisions").EnumerateArray());

        using (var scope = _factory.Services.CreateScope())
        {
            var reader = scope.ServiceProvider.GetRequiredService<IGstFilingProfileReader>();
            var tenantScope = scope.ServiceProvider.GetRequiredService<Application.Common.Interfaces.ITenantWriteScope>();
            var uow = scope.ServiceProvider.GetRequiredService<Domain.Interfaces.IUnitOfWork>();
            await uow.BeginTransactionAsync();
            await tenantScope.EnterAsync(shopId);
            var inForce = await reader.InForceOnAsync(shopId, today);
            await uow.RollbackTransactionAsync();
            Assert.NotNull(inForce);
            Assert.Equal(1, inForce.Revision);
            Assert.Equal(GstFilingFrequency.Quarterly, inForce.FilingFrequency);
            Assert.Equal(AggregateTurnoverBand.UpToFiveCrore, inForce.TurnoverBand);
        }

        await using (var db = CreateDbContext())
        {
            var membership = await db.ShopMemberships.SingleAsync(m => m.ShopId == shopId);
            membership.ChangeAuthority(ShopRole.Manager, MembershipStatus.Active);
            await db.SaveChangesAsync();
        }

        using var managerLogin = await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = Password });
        managerLogin.EnsureSuccessStatusCode();
        var managerToken = (await managerLogin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;

        using var managerGet = new HttpRequestMessage(HttpMethod.Get, $"/api/shops/{shopId}/gst-filing-profile");
        managerGet.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        using var managerGetResponse = await client.SendAsync(managerGet);
        Assert.Equal(HttpStatusCode.OK, managerGetResponse.StatusCode);

        using var managerPut = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{shopId}/gst-filing-profile");
        ConfigureManagerDeclaration(quarterStart, managerToken, managerPut);
        using var managerPutResponse = await client.SendAsync(managerPut);
        Assert.Equal(HttpStatusCode.Forbidden, managerPutResponse.StatusCode);

        await using (var db = CreateDbContext())
        {
            var membership = await db.ShopMemberships.SingleAsync(m => m.ShopId == shopId);
            membership.ChangeAuthority(ShopRole.Staff, MembershipStatus.Active);
            await db.SaveChangesAsync();
        }

        await VerifyStaffAccessForbiddenAsync(client, shopId, email);
    }

    private static async Task VerifyStaffAccessForbiddenAsync(HttpClient client, Guid shopId, string email)
    {
        using var staffLogin = await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = Password });
        staffLogin.EnsureSuccessStatusCode();
        var staffToken = (await staffLogin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;

        using var staffGet = new HttpRequestMessage(HttpMethod.Get, $"/api/shops/{shopId}/gst-filing-profile");
        staffGet.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        using var staffGetResponse = await client.SendAsync(staffGet);
        Assert.Equal(HttpStatusCode.Forbidden, staffGetResponse.StatusCode);
    }

    private static void ConfigureManagerDeclaration(
        DateOnly quarterStart,
        string managerToken,
        HttpRequestMessage managerPut)
    {
        managerPut.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        managerPut.Content = JsonContent.Create(new
        {
            effectiveFrom = quarterStart.AddMonths(3),
            filingFrequency = "Monthly",
            turnoverBand = "UpToFiveCrore",
            registrationDate = (string?)null,
            expectedRevision = 1,
            reason = "Manager attempt",
        });
    }

    [Fact]
    public async Task ConcurrentPutsWithSameExpectedRevision_OneSucceedsAndOneGetsRevisionConflict()
    {
        using var client = CreateClient();
        var (shopId, token, _) = await CreateRegularShopAsync(client, "race");
        var today = BusinessDates.Today;
        var quarterStart = new DateOnly(today.Year, ((today.Month - 1) / 3) * 3 + 1, 1);

        async Task<HttpResponseMessage> SendAsync(string frequency, string reason)
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{shopId}/gst-filing-profile");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Content = JsonContent.Create(new
            {
                effectiveFrom = quarterStart,
                filingFrequency = frequency,
                turnoverBand = "UpToFiveCrore",
                registrationDate = (string?)null,
                expectedRevision = 0,
                reason,
            });
            return await client.SendAsync(request);
        }

        var responses = await Task.WhenAll(
            SendAsync("Monthly", "Concurrent request A"),
            SendAsync("Quarterly", "Concurrent request B"));

        try
        {
            var statuses = responses.Select(r => r.StatusCode).OrderBy(s => s).ToArray();
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], statuses);

            var conflict = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
            var problem = await conflict.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("GstFilingProfile.RevisionConflict", problem.GetProperty("title").GetString());
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task RuntimeRole_CannotUpdateOrDeleteRecordedRevisions()
    {
        using var client = CreateClient();
        var (shopId, token, _) = await CreateRegularShopAsync(client, "immutable");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var today = BusinessDates.Today;
        var firstOfMonth = new DateOnly(today.Year, today.Month, 1);
        using var put = await client.PutAsJsonAsync(
            $"/api/shops/{shopId}/gst-filing-profile",
            new
            {
                effectiveFrom = firstOfMonth,
                filingFrequency = "Monthly",
                turnoverBand = "UpToFiveCrore",
                registrationDate = (string?)null,
                expectedRevision = 0,
                reason = "Immutable record test",
            });
        put.EnsureSuccessStatusCode();

        var runtimeConnection = RestrictedRuntimeRole.ConnectionStringFor(_factory.MigratorConnectionString);
        await using var conn = new NpgsqlConnection(runtimeConnection);
        await conn.OpenAsync();

        await using (var scope = new NpgsqlCommand("select set_config('app.active_shop_id', @shop, false)", conn))
        {
            scope.Parameters.AddWithValue("shop", shopId.ToString());
            await scope.ExecuteNonQueryAsync();
        }

        await using var update = new NpgsqlCommand(
            "update shop_gst_filing_profile_revisions set reason = 'Tampered' where shop_id = @shop",
            conn);
        update.Parameters.AddWithValue("shop", shopId);
        var updateEx = await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, updateEx.SqlState);

        await using var delete = new NpgsqlCommand(
            "delete from shop_gst_filing_profile_revisions where shop_id = @shop",
            conn);
        delete.Parameters.AddWithValue("shop", shopId);
        var deleteEx = await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, deleteEx.SqlState);
    }

    [Fact]
    public async Task TradingSuspendedShop_RefusesPutAtSource_AllowsGetHistory()
    {
        using var host = new ApiWebApplicationFactory(
            fixture,
            runtimeIdentityOutsideRequests: true,
            clock: _clock);
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shopId, token, _) = await CreateRegularShopAsync(client, "suspended");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        await BindAndApplyTradingSuspensionAsync(host, shopId);

        using var get = await client.GetAsync($"/api/shops/{shopId}/gst-filing-profile");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);

        var today = BusinessDates.Today;
        var firstOfMonth = new DateOnly(today.Year, today.Month, 1);
        using var put = await client.PutAsJsonAsync(
            $"/api/shops/{shopId}/gst-filing-profile",
            new
            {
                effectiveFrom = firstOfMonth,
                filingFrequency = "Monthly",
                turnoverBand = "UpToFiveCrore",
                registrationDate = (string?)null,
                expectedRevision = 0,
                reason = "Attempt during suspension",
            });
        Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    private async Task BindAndApplyTradingSuspensionAsync(ApiWebApplicationFactory host, Guid shopId)
#pragma warning restore CA1506
    {
        var now = _clock.Now;
        var accountId = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        var termId = Guid.NewGuid();

        await using (var db = CreateDbContext(host.MigratorConnectionString))
        {
            var membership = await db.ShopMemberships.SingleAsync(m => m.ShopId == shopId);
            foreach (var kind in new[] { "Granted", "Accepted" })
            {
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO public.shop_affiliation_consent_events (id, shop_id, account_id, request_id,
                        actor_id, membership_id, authority_version, operation_key, kind, recorded_at, term_id,
                        shop_name, owner_name, request_expires_at)
                    VALUES ({Guid.NewGuid()}, {shopId}, {accountId}, {requestId},
                        {membership.UserId}, {membership.Id}, {membership.AuthorityVersion}, {Guid.NewGuid()}, {kind}, {now},
                        {termId}, {"Shop suspended"}, {"Asha Rao"}, {now.AddDays(15)})
                    """);
            }
        }

        var snapshot = new EntitlementSnapshotV1(
            1,
            EntitlementSnapshotsV1.PolicyVersion,
            Guid.NewGuid(),
            accountId,
            shopId,
            requestId,
            new(1, now, "Trading", null),
            new(1, now, "Active", termId, "Paid", now.AddDays(-1), now.AddDays(30), now.AddDays(30), 2, 3));
        var body = JsonSerializer.SerializeToUtf8Bytes(snapshot, EntitlementSnapshotsV1.Json);
        var proof = new VerifiedServiceAssertion(
            Guid.NewGuid(),
            "test-key",
            "test-public-key",
            now,
            now.AddMinutes(1),
            SignedServiceAssertion.Digest(body),
            "fixture-verified-assertion");

        await using (var runtimeDb = CreateDbContext(RestrictedRuntimeRole.ConnectionStringFor(host.MigratorConnectionString)))
        {
            var fence = new ShopLicenceFence(runtimeDb, new LicenceActionPolicy(), _clock);
            var applied = await new EntitlementProjectionStore(runtimeDb, _clock, fence)
                .ApplyAsync(snapshot, body, proof, CancellationToken.None);
            Assert.False(applied.IsError);
            var ack = JsonSerializer.Deserialize<EntitlementAcknowledgementV1>(applied.Value, EntitlementSnapshotsV1.Json);
            Assert.Equal("Applied", ack?.Outcome);
        }

        await using (var db = CreateDbContext(host.MigratorConnectionString))
        {
            Assert.Equal(1, await db.Database.ExecuteSqlAsync($"""
                UPDATE public.shop_license_states SET enforcement_activated_at = {now}
                WHERE shop_id = {shopId}
                """));
        }
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        private long _ticks = now.UtcTicks;

        public DateTimeOffset Now
        {
            get => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
            set => Interlocked.Exchange(ref _ticks, value.UtcTicks);
        }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
