using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class BillingManagerRemovalTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task OwnerRemovesAcceptedManager_RecordsEvidenceAndPreservesOwner()
    {
        await using var scenario = await StartAsync();
        using var removed = await scenario.RemoveAsync();
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        var result = await ReadAsync(removed);
        Assert.Equal("Removed", result.GetProperty("status").GetString());
        Assert.Equal(2, result.GetProperty("revision").GetInt32());
        Assert.Equal(scenario.Member, result.GetProperty("memberId").GetGuid());
        Assert.Equal(1L, await scenario.CountAsync("SELECT count(*) FROM billing_member_removals"));
        var roster = await scenario.Owner.GetFromJsonAsync<JsonElement>(scenario.Path + "/members");
        Assert.Equal("Owner", Assert.Single(roster.GetProperty("members").EnumerateArray()).GetProperty("role").GetString());
    }

    [Fact]
    public async Task RevokedManager_ExistingSessionCannotReadOrActOnAccount()
    {
        await using var scenario = await StartAsync();
        var manager = scenario.Manager;
        var shopAccess = await manager.GetStringAsync("/api/shops/me");
        Assert.Contains(scenario.Shop.ToString("D"), shopAccess, StringComparison.OrdinalIgnoreCase);
        var other = await CreateAsync(manager);
        var action = new { operationKey = Guid.NewGuid(), shopId = scenario.Shop, withoutCoverage = true };
        var paths = new[] { "/access", "/members", "/affiliations" };
        foreach (var path in paths)
        {
            using var allowed = await manager.GetAsync(scenario.Path + path);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var before = await manager.PostAsJsonAsync(scenario.Path + "/affiliations", action);
        Assert.Equal(HttpStatusCode.Created, before.StatusCode);
        var request = (await ReadAsync(before)).GetProperty("requestId").GetGuid();
        var consent = $"{scenario.Path}/affiliations/{scenario.Shop:D}/{request:D}/consent";
        using var removed = await scenario.RemoveAsync();
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        foreach (var path in paths)
        {
            await AssertDeniedAsync(await manager.GetAsync(scenario.Path + path));
        }

        await AssertDeniedAsync(await manager.PostAsJsonAsync(scenario.Path + "/affiliations", action));
        await AssertDeniedAsync(
            await manager.PostAsJsonAsync(scenario.Path + "/affiliations", action with { operationKey = Guid.NewGuid() }));

        using var shopConsent = await manager.GetAsync(consent);
        Assert.Equal(HttpStatusCode.OK, shopConsent.StatusCode);
        var list = await manager.GetFromJsonAsync<JsonElement>("/api/billing/accounts");
        Assert.Equal(other, Assert.Single(list.GetProperty("accounts").EnumerateArray()).GetProperty("accountId").GetGuid());
        Assert.Equal(shopAccess, await manager.GetStringAsync("/api/shops/me"));
        Assert.Equal(scenario.ShopAuthorities, await ShopAuthoritiesAsync(database, scenario.Slot));
    }

    [Fact]
    public async Task RemovalRetry_ReplaysOnlyForLiveOwnerAndOriginalPayload()
    {
        await using var scenario = await StartAsync();
        await AssertDeniedAsync(await scenario.RemoveAsync(caller: scenario.Manager));
        await AssertCodeAsync(
            await scenario.RemoveAsync(member: scenario.OwnerMember),
            HttpStatusCode.Conflict,
            "Billing.OwnerRemovalForbidden");
        await AssertCodeAsync(await scenario.RemoveAsync(member: Guid.NewGuid()), HttpStatusCode.NotFound, "Billing.MemberUnavailable");
        await AssertCodeAsync(await scenario.RemoveAsync(version: 2), HttpStatusCode.Conflict, "Billing.MemberVersionConflict");

        using var first = await scenario.RemoveAsync();
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var body = await first.Content.ReadAsStringAsync();
        using var replay = await scenario.RemoveAsync();
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(body, await replay.Content.ReadAsStringAsync());
        await AssertDeniedAsync(await scenario.RemoveAsync(caller: scenario.Manager));
        await AssertCodeAsync(await scenario.RemoveAsync(reason: "Changed"), HttpStatusCode.Conflict, "Billing.OperationPayloadMismatch");
        await AssertCodeAsync(
            await scenario.RemoveAsync(member: Guid.NewGuid()),
            HttpStatusCode.Conflict,
            "Billing.OperationPayloadMismatch");
        await AssertCodeAsync(await scenario.RemoveAsync(key: Guid.NewGuid()), HttpStatusCode.Conflict, "Billing.MemberVersionConflict");
        Assert.Equal(1L, await scenario.CountAsync("SELECT count(*) FROM billing_member_removals"));
    }

    [Fact]
    public async Task ConcurrentRemoval_OnlyOneTransitionCommits()
    {
        await using var scenario = await StartAsync();
        var results = await Task.WhenAll(scenario.RemoveAsync(), scenario.RemoveAsync(), scenario.RemoveAsync(key: Guid.NewGuid()));
        using var first = results[0];
        using var replay = results[1];
        using var distinct = results[2];
        var winner = first.StatusCode == HttpStatusCode.OK ? first : distinct;
        Assert.Equal(HttpStatusCode.OK, winner.StatusCode);
        Assert.Equal(first.StatusCode, replay.StatusCode);
        Assert.Equal(first.StatusCode == HttpStatusCode.OK ? HttpStatusCode.Conflict : HttpStatusCode.OK, distinct.StatusCode);
        Assert.Equal(1L, await scenario.CountAsync("SELECT count(*) FROM billing_member_removals"));
        Assert.Equal(1L, await scenario.CountAsync("SELECT count(*) FROM billing_account_members WHERE role = 1 AND status = 1"));
    }

    private async Task<Scenario> StartAsync(
        ShopAffiliationTests.CaptureDelivery? capture = null,
        RSA? deliveryKey = null,
        LicensingSlotLease? slot = null)
    {
        var ownsSlot = slot is null;
        var leasedSlot = slot ?? await database.AcquireSlotAsync();
        BillingDelegationFixture? fixture = null;
        Scenario? scenario = null;
        try
        {
            await database.PrepareMerchantAsync(leasedSlot);
            await LicensingPostgreSqlFixture.ExecuteAsync(
                database.Bootstrap(LicensingPostgreSqlFixture.MerchantDatabase, leasedSlot),
                "TRUNCATE public.rate_limit_buckets");
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            fixture = await BillingDelegationFixture.CreateAsync(database, leasedSlot);
#pragma warning restore CA2000
            fixture.Clock.Now = BillingAccountsFixture.WholeSecondNow();
            var settings = deliveryKey is null ? fixture.LicensingSettings() : ShopAffiliationTests.LicensingSettings(fixture, deliveryKey);
            settings["LicensingDatabase:MaxPoolSize"] = "4";

            if (leasedSlot.CanUseHostPool && deliveryKey is null)
            {
                settings.TryAdd("Payments:ReconcileInBackground", "false");
                var hostPool = leasedSlot.HostPool;
                var pooledLicensing = hostPool.AcquireLicensingHost(
                    fixture.Runtime,
                    settings,
                    fixture.Clock,
                    fixture.Clock,
                    new LicensingHostOptions(PublishEntitlements: true));
                var delegationHandler = capture?.Attach(pooledLicensing.Api.Server.CreateHandler())
                    ?? (HttpMessageHandler)pooledLicensing.Api.Server.CreateHandler();
                var pooledMerchant = hostPool.AcquireMerchantHost(
                    fixture,
                    [],
                    fixture.Clock,
                    fixture.Clock,
                    delegationHandler,
                    new MerchantHostDelivery());
                scenario = new Scenario(
                    database,
                    fixture,
                    pooledLicensing.Api,
                    pooledMerchant.Api,
                    leasedSlot,
                    ownsSlot,
                    ownsLicensing: false,
                    ownsMerchant: false,
                    onDispose: async () =>
                    {
                        LicensingClassHostPool.ReleaseMerchantHost(pooledMerchant);
                        await hostPool.ReleaseLicensingHostAsync(pooledLicensing);
                    });
            }
            else
            {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
                var licensing = BillingAccountsFixture.LicensingApi(fixture, settings: settings);
#pragma warning restore CA2000
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
                var merchant = fixture.MerchantApi(
                    handler: () => capture?.Attach(
                        licensing.Server.CreateHandler()) ?? (HttpMessageHandler)licensing.Server.CreateHandler(),
                    configure: services => services.AddSingleton<TimeProvider>(fixture.Clock),
                    settings: deliveryKey is null ? null : ShopAffiliationTests.MerchantSettings(deliveryKey));
#pragma warning restore CA2000
                scenario = new Scenario(database, fixture, licensing, merchant, leasedSlot, ownsSlot);
            }

            await scenario.ArrangeAsync();
            return scenario;
        }
        catch
        {
            await DisposeFailedStartupAsync(ownsSlot, leasedSlot, fixture, scenario);
            throw;
        }
    }

    private static async Task DisposeFailedStartupAsync(
        bool ownsSlot,
        LicensingSlotLease leasedSlot,
        BillingDelegationFixture? fixture,
        Scenario? scenario)
    {
        if (scenario is not null)
        {
            await scenario.DisposeAsync();
        }
        else
        {
            if (fixture is not null)
            {
                await fixture.DisposeAsync();
            }

            if (ownsSlot)
            {
                leasedSlot.Dispose();
            }
        }
    }

    internal static async Task<Guid> SeedShopAsync(LicensingPostgreSqlFixture database, Guid actor, LicensingSlotLease slot)
    {
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(database.Bootstrap(LicensingPostgreSqlFixture.MerchantDatabase, slot).ConnectionString)
            .UseSnakeCaseNamingConvention().Options);
        var shop = Shop.Create("Removal fixture shop", "Fixture Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        db.Shops.Add(shop);
        db.ShopMemberships.Add(ShopMembership.Create(shop.Id, actor, ShopRole.Owner, isDefault: true));
        await db.SaveChangesAsync();
        return shop.Id;
    }

    internal static async Task<string> ShopAuthoritiesAsync(LicensingPostgreSqlFixture database, LicensingSlotLease slot) =>
        (string)(await LicensingPostgreSqlFixture.ReadScalarAsync(database.Bootstrap(LicensingPostgreSqlFixture.MerchantDatabase, slot),
            """
            SELECT string_agg(id || ':' || shop_id || ':' || user_id || ':' || role || ':' || status || ':' ||
                authority_version, ',' ORDER BY id)
            FROM public.shop_memberships
            """))!;

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) => response.Content.ReadFromJsonAsync<JsonElement>();

    private static Task AssertDeniedAsync(HttpResponseMessage response) =>
        AssertCodeAsync(response, HttpStatusCode.Forbidden, "Billing.AccountAccessDenied");

    private static async Task AssertCodeAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        using (response)
        {
            Assert.Equal(status, response.StatusCode);
            Assert.Equal(code, (await ReadAsync(response)).GetProperty("code").GetString());
        }
    }

    internal static async Task<Guid> CreateAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/billing/accounts",
            new { operationKey = Guid.NewGuid(), name = "Removal fixture account" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadAsync(response)).GetProperty("accountId").GetGuid();
    }

    internal sealed class Scenario(
        LicensingPostgreSqlFixture database,
        BillingDelegationFixture fixture,
        LicensingApiFactory licensing,
        MerchantStartupProbeFactory merchant,
        LicensingSlotLease slot,
        bool ownsSlot = false,
        bool ownsLicensing = true,
        bool ownsMerchant = true,
        Func<ValueTask>? onDispose = null) : IAsyncDisposable
    {
        private readonly Guid _key = Guid.NewGuid();
        public HttpClient Owner { get; } = merchant.CreateClient();
        public HttpClient Manager { get; } = merchant.CreateClient();
        public string Path { get; private set; } = "";
        public Guid Account => Guid.Parse(Path.Split('/')[^1]);
        public Guid OwnerActor { get; private set; }
        public Guid ManagerActor { get; private set; }
        public BillingDelegationFixture Fixture => fixture;
        public LicensingApiFactory Licensing => licensing;
        internal LicensingSlotLease Slot => slot;
        public Guid Member { get; private set; }
        public string OwnerEmail { get; } = BillingAccountsFixture.UniqueEmail();
        public string ManagerEmail { get; } = BillingAccountsFixture.UniqueEmail();
        public Guid OwnerMember { get; private set; }
        public Guid Shop { get; private set; }
        public string ShopAuthorities { get; private set; } = "";

        public async Task ArrangeAsync()
        {
            OwnerActor = await BillingDelegationTests.SeedMerchantAsync(merchant.Services, OwnerEmail);
            ManagerActor = await BillingDelegationTests.SeedMerchantAsync(merchant.Services, ManagerEmail);
            Shop = await SeedShopAsync(database, ManagerActor, slot);
            ShopAuthorities = await ShopAuthoritiesAsync(database, slot);
            Owner.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                await BillingDelegationTests.LoginAsync(Owner, OwnerEmail));
            Manager.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                await BillingDelegationTests.LoginAsync(Manager, ManagerEmail));
            Path = $"/api/billing/accounts/{await CreateAsync(Owner):D}";
            using var issue = await Owner.PostAsJsonAsync(Path + "/invitations", new
            {
                operationKey = Guid.NewGuid(),
                expectedOwnerRevision = 1,
                recipientKind = "email",
                recipient = ManagerEmail,
            });
            Assert.Equal(HttpStatusCode.Accepted, issue.StatusCode);
            var inbox = await Manager.GetFromJsonAsync<JsonElement>("/api/billing/invitations");
            var invitation = Assert.Single(inbox.GetProperty("invitations").EnumerateArray()).GetProperty("invitationId").GetGuid();
            using var accepted = await Manager.PostAsJsonAsync($"/api/billing/invitations/{invitation:D}/accept",
                new { expectedInvitationRevision = 1 });
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
            var roster = await Owner.GetFromJsonAsync<JsonElement>(Path + "/members");
            var members = roster.GetProperty("members").EnumerateArray().ToArray();
            Member = Assert.Single(members, row => row.GetProperty("role").GetString() == "Manager").GetProperty("memberId").GetGuid();
            OwnerMember = Assert.Single(members, row => row.GetProperty("isCurrent").GetBoolean()).GetProperty("memberId").GetGuid();
        }

        public Task<HttpResponseMessage> RemoveAsync(Guid? member = null, int version = 1, Guid? key = null,
            string reason = "Delegation ended", HttpClient? caller = null) =>
            (caller ?? Owner).PostAsJsonAsync($"{Path}/members/{member ?? Member:D}/remove",
                new { operationKey = key ?? _key, expectedVersion = version, reason });

        public Task<long> CountAsync(string sql) => BillingAccountsFixture.CountAsync(database, fixture, sql);

        public async ValueTask DisposeAsync()
        {
            try
            {
                Owner.Dispose();
                Manager.Dispose();
                if (onDispose is not null)
                {
                    await onDispose();
                }

                if (ownsMerchant)
                {
                    await merchant.DisposeAsync();
                }

                if (ownsLicensing)
                {
                    await licensing.DisposeAsync();
                }

                await fixture.DisposeAsync();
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
}
