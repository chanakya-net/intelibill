using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Local ComplimentaryGrant fixture: one licensing host on its own migrated database with a real Licensing Manager signed in
/// with password + TOTP. The lifecycle (status) clock is fixed and separate from the session/MFA clock, so grant
/// boundaries are evaluated at exact instants without forging session times.
/// </summary>
internal sealed class ComplimentaryGrantFixture(CatalogueAdminFixture provider, BillingDelegationClock lifecycle) : IAsyncDisposable
{
    internal static readonly DateTimeOffset Now = AccessStatusFixture.Utc("2027-03-01T00:00:00Z");
    // 1 March 2027 00:00 IST to 1 April 2027 00:00 IST, end-exclusive.
    internal static readonly DateTimeOffset Starts = AccessStatusFixture.Utc("2027-02-28T18:30:00Z");
    internal static readonly DateTimeOffset Ends = AccessStatusFixture.Utc("2027-03-31T18:30:00Z");

    internal CatalogueAdminFixture Provider { get; } = provider;
    internal BillingDelegationClock Lifecycle { get; } = lifecycle;
    internal NpgsqlConnectionStringBuilder Owner => Provider.Superuser;

    internal static async Task<ComplimentaryGrantFixture> StartAsync(LicensingPostgreSqlFixture database, DateTimeOffset? at = null,
        IReadOnlyDictionary<string, string?>? overrides = null, bool publishEntitlements = true)
    {
        var lifecycle = new BillingDelegationClock { Now = at ?? Now };
        var provider = await CatalogueAdminFixture.StartAsync(database, overrides,
            services =>
            {
                services.AddKeyedSingleton<TimeProvider>(AccessStatusFixture.StatusClockKey, lifecycle);
                if (!publishEntitlements) services.AddPreEntitlementPublisher();
            });
        return new(provider, lifecycle);
    }

    internal Task<(SessionRefreshCookieBrowser Manager, string Seed)> ManagerAsync() => Provider.ManagerAsync();

    /// <summary>An account with <paramref name="shops"/> affiliated shops and no coverage term of their own.</summary>
    internal async Task<(Guid Account, Guid Payer, Guid[] Shops)> SeedAccountAsync(int shops)
    {
        var (account, payer) = await AccessStatusFixture.SeedAccountAsync(Owner);
        var ids = new Guid[shops];
        for (var index = 0; index < shops; index++)
        {
            ids[index] = Guid.NewGuid();
            await AccessStatusFixture.AffiliateAsync(Owner, account, payer, ids[index], Guid.NewGuid(), null,
                Now.AddDays(-30), null);
        }
        return (account, payer, ids);
    }

    /// <summary>A shop affiliated with the account, optionally assigned its own seeded baseline term.</summary>
    internal async Task<Guid> AffiliatedShopAsync(Guid account, Guid payer, AccessStatusFixture.TermSeed? seed = null)
    {
        var shop = Guid.NewGuid();
        Guid? term = seed is null ? null : await AccessStatusFixture.SeedTermAsync(Owner, account, seed);
        await AccessStatusFixture.AffiliateAsync(Owner, account, payer, shop, Guid.NewGuid(), term,
            seed?.StartsAt ?? Now.AddDays(-30), seed?.EndsAt);
        return shop;
    }

    internal static async Task<JsonElement> GrantAsync(SessionRefreshCookieBrowser manager, Guid account, object draft, Guid? key = null)
    {
        var preview = await PreviewAsync(manager, account, draft);
        using var response = await PostAsync(manager, Base(account), Confirm(preview, key ?? Guid.NewGuid()));
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await CatalogueAdminFixture.BodyAsync(response);
    }

    internal static string Base(Guid account) => $"/api/admin/accounts/{account:D}/grants/complimentary";

    internal static object Draft(Guid[] shops, DateTimeOffset? starts = null, DateTimeOffset? ends = null,
        int memberAllowance = 4, string reason = "Launch partner courtesy access") => new
    {
        shopIds = shops,
        startsAt = (starts ?? Starts).ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        endsAt = (ends ?? Ends).ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        memberAllowance,
        reason,
    };

    internal static object Confirm(JsonElement preview, Guid operationKey, bool confirmed = true) => new
    {
        operationKey,
        shopIds = preview.GetProperty("shopIds").EnumerateArray().Select(item => item.GetGuid()).ToArray(),
        startsAt = preview.GetProperty("startsAt").GetString(),
        endsAt = preview.GetProperty("endsAt").GetString(),
        memberAllowance = preview.GetProperty("memberAllowance").GetInt32(),
        reason = preview.GetProperty("reason").GetString(),
        expectedVersion = preview.GetProperty("expectedVersion").GetInt64(),
        sourceHash = preview.GetProperty("sourceHash").GetString(),
        confirmed,
    };

    internal static async Task<HttpResponseMessage> PostAsync(SessionRefreshCookieBrowser browser, string path, object body,
        string origin = SessionRefreshCookieBrowser.Origin) =>
        await browser.SendAsync(HttpMethod.Post, path, body, await CatalogueAdminFixture.ProofAsync(browser), origin);

    internal static async Task<HttpResponseMessage> PostRawAsync(SessionRefreshCookieBrowser browser, string path, string json) =>
        await browser.SendAsync(HttpMethod.Post, path, new StringContent(json, Encoding.UTF8, "application/json"),
            await CatalogueAdminFixture.ProofAsync(browser));

    internal static async Task<JsonElement> PreviewAsync(SessionRefreshCookieBrowser manager, Guid account, object draft)
    {
        using var response = await PostAsync(manager, Base(account) + "/preview", draft);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {body}");
        Assert.True(response.Headers.CacheControl?.NoStore);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    internal static async Task<JsonElement> ShopStatusAsync(SessionRefreshCookieBrowser reader, Guid account, Guid shop)
    {
        using var response = await reader.SendAsync(HttpMethod.Get, $"/api/admin/accounts/{account:D}/shops/{shop:D}/status");
        return await CatalogueAdminFixture.BodyAsync(response);
    }

    internal async Task<long> CountAsync(string sql) => (long)(await Provider.ScalarAsync(sql))!;

    public ValueTask DisposeAsync() => Provider.DisposeAsync();
}
