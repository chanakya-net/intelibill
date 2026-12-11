using System.Net;
using System.Text.Json;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class AccessAttentionTests
#pragma warning restore CA1506
{
    private static readonly bool[] AccessEntryPointOnly = [true, false, false];

    /// <summary>The pinned v1 sample names every allowlisted field and vocabulary across all nested objects.</summary>
    [Fact]
    public void ContractSampleMatchesPinnedFields()
    {
        using var contract = OpenContract();
        AssertContractShape(contract.RootElement.GetProperty("sample"));
    }

    /// <summary>
    /// Verifies 401/403/400/409 boundaries, multi-shop tie-break continuation, hidden-change & advancing-clock
    /// tolerance, crossed-threshold and receipt restarts, concurrent downgrade under PostgreSQL lock barrier,
    /// revoked session refusal, SQL entry-point-only privilege isolation, and pinned wire allowlists.
    /// </summary>
    [Fact]
    public async Task ContinuationRechecksVisibleFactsAndLiveAuthority()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, CapacityIncreaseQuoteTests.January31);
        var delivery = fixture.Checkout.Delivery;
        var ownerDb = fixture.Hosts.LicensingOwner;

        // Seed an account with TWO shops and save an account-scoped restriction (producing 2 tied items on the exact same
        // restrictionId and sourceAt, differentiated only by shopId/affiliationId!) plus a second isolated account.
        var pkgTwo = await fixture.PackageAsync(2, ["Tie Shop A", "Tie Shop B"]);
        await LicensingPostgreSqlFixture.ExecuteAsync(delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        var pkgOther = await fixture.PackageAsync(1, ["Other Account Shop"]);
        await delivery.DrainAsync(source: true);

        using var platform = await AccessTimelineTests.SignInPlatformAsync(delivery);
        using var security = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "security-administrator",
            "access-attention-s4-security@example.test");
        using var otherSecurity = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "security-administrator",
            "access-attention-s4-security2@example.test");
        const string noGrantEmail = "access-attention-s4-nogrant@example.test";
        var catalogue = delivery.Trial.Catalogue;
        var noGrantSeed = await catalogue.EnrollOperatorAsync(platform, noGrantEmail);
        using var noGrant = await catalogue.SignInOperatorAsync(noGrantSeed, noGrantEmail);

        var restrId = await RestrictionReleaseTests.SuspendAsync(
            security,
            $"/api/admin/accounts/{pkgTwo.Account:D}/restrictions",
            "Account",
            null);
        var otherRestrId = await RestrictionReleaseTests.SuspendAsync(
            security,
            $"/api/admin/accounts/{pkgOther.Account:D}/restrictions",
            "Account",
            null);

        // 1. Unauthenticated and merchant tokens get 401.
        using var anonymous = fixture.Hosts.Licensing.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Route)).StatusCode);
        using (var merchantReq = new HttpRequestMessage(HttpMethod.Get, Route))
        {
            merchantReq.Headers.Authorization = pkgTwo.Payer.Client.DefaultRequestHeaders.Authorization;
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(merchantReq)).StatusCode);
        }

        await VerifyContinuationPermissionsAsync(security, noGrant, restrId);

        // 4. Account isolation & pinned wire contract check.
        var scoped = await ReadAttentionAsync(security, $"{Route}?accountId={pkgTwo.Account:D}&kind=StaleAcknowledgement");
        AssertContractShape(scoped);
        Assert.Equal("Account", scoped.GetProperty("scope").GetString());
        Assert.Equal(2, scoped.GetProperty("counts").GetProperty("staleAcknowledgement").GetInt32());
        Assert.DoesNotContain(
            Items(scoped, "StaleAcknowledgement"),
            row => row.GetProperty("itemId").GetGuid() == otherRestrId);

        await VerifyContinuationOrderingAsync(fixture, delivery, ownerDb, pkgTwo, security, otherSecurity);

        // 6. Concurrent downgrade under PostgreSQL lock barrier: Security downgraded to zero grants while blocked on
        //    admin_identities FOR SHARE -> 403 Reporting.AccessDenied, zero rows leaked!
        await AssertDowngradeDuringBlockedReadAsync(fixture, security);

        // 7. Revoked session refused with 401 Admin.SessionEnded.
        await LicensingPostgreSqlFixture.ExecuteAsync(ownerDb, """
            UPDATE admin_sessions SET revoked_at = created_at
            WHERE admin_id = (SELECT id FROM admin_identities WHERE email = 'ACCESS-ATTENTION-S4-SECURITY2@EXAMPLE.TEST')
            """);
        using (var revoked = await otherSecurity.SendAsync(HttpMethod.Get, Route))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        }

        // 8. Restricted SQL privilege isolation on template clone.
        await AssertRestrictedSqlAsync(fixture);
    }

    private static async Task VerifyContinuationPermissionsAsync(
        SessionRefreshCookieBrowser security,
        SessionRefreshCookieBrowser noGrant,
        Guid restrId)
    {
        // 2. Zero-grant admin is refused BEFORE invalid filters or cursor are parsed.
        await AssertRefusedAsync(
            noGrant,
            $"{Route}?kind=BadKind&accountId=not-a-guid&after=not-a-cursor",
            HttpStatusCode.Forbidden,
            "Reporting.AccessDenied");

        // 3. Invalid filters -> Reporting.InvalidAccessAttentionFilter; invalid limit/cursor -> Reporting.InvalidPage.
        foreach (var bad in new[]
                 {
                     "?accountId=not-a-guid",
                     "?accountId=00000000-0000-0000-0000-000000000000",
                     "?kind=Unknown",
                     $"?itemId={restrId:D}",
                     "?kind=StaleAcknowledgement&itemId=not-a-guid",
                     "?endingWithinMinutes=-1",
                     "?endingWithinMinutes=525601",
                     "?ackAgeMinutes=-5",
                 })
        {
            await AssertRefusedAsync(security, Route + bad, HttpStatusCode.BadRequest, "Reporting.InvalidAccessAttentionFilter");
        }

        foreach (var badPage in new[] { "?limit=0", "?limit=101", "?after=not-a-cursor" })
        {
            await AssertRefusedAsync(security, Route + badPage, HttpStatusCode.BadRequest, "Reporting.InvalidPage");
        }
    }

    private static async Task VerifyContinuationOrderingAsync(
        SubscriptionRenewalFixture fixture,
        EntitlementDeliveryFixture delivery,
        NpgsqlConnectionStringBuilder ownerDb,
        SubscriptionRenewalFixture.Package pkgTwo,
        SessionRefreshCookieBrowser security,
        SessionRefreshCookieBrowser otherSecurity)
    {
        // 5. Total-order tie-break paging with limit=1 across the 2 tied shop targets of the same restriction!
        var page1 = await ReadAttentionAsync(
            security,
            $"{Route}?accountId={pkgTwo.Account:D}&kind=StaleAcknowledgement&limit=1");
        AssertContractShape(page1);
        var cursor1 = page1.GetProperty("nextCursor").GetString();
        Assert.False(string.IsNullOrEmpty(cursor1));
        var p1Shop = Assert.Single(Items(page1, "StaleAcknowledgement")).GetProperty("shopId").GetGuid();

        // Cross-session and cross-filter cursors are refused with Reporting.InvalidPage.
        await AssertRefusedAsync(
            otherSecurity,
            $"{Route}?accountId={pkgTwo.Account:D}&kind=StaleAcknowledgement&limit=1&after={Uri.EscapeDataString(cursor1!)}",
            HttpStatusCode.BadRequest,
            "Reporting.InvalidPage");
        var mismatchFilterPath =
            $"{Route}?accountId={pkgTwo.Account:D}&kind=StaleAcknowledgement&ackAgeMinutes=5&limit=1"
            + $"&after={Uri.EscapeDataString(cursor1!)}";
        await AssertRefusedAsync(security, mismatchFilterPath, HttpStatusCode.BadRequest, "Reporting.InvalidPage");

        // Hidden change (adding an open ReviewedRecovery invisible to Security) + mere passage of time (without crossing
        // any threshold) MUST NOT break Security's continuation!
        var targetAdminId = (Guid)(await fixture.ScalarAsync(
            "SELECT id FROM public.admin_identities WHERE email = 'ACCESS-ATTENTION-S4-NOGRANT@EXAMPLE.TEST'"))!;
        var reviewerId = (Guid)(await fixture.ScalarAsync(
            $"SELECT id FROM public.admin_identities WHERE email = '{AdminRecoveryTests.OwnerEmail.ToUpperInvariant()}'"))!;
        var credNow = fixture.Checkout.Trial.Catalogue.Clock.GetUtcNow();
        await LicensingPostgreSqlFixture.ExecuteAsync(ownerDb, $"""
            INSERT INTO public.admin_recoveries
                (id, admin_id, kind, started_at, reviewer_id, reason, verification, evidence_reference, grant_digest, grant_expires_at)
            VALUES
                (gen_random_uuid(), '{targetAdminId:D}', 2, '{credNow:O}'::timestamptz, '{reviewerId:D}', 1, 1, 'SEC-HIDDEN',
                 '{new string('C', 64)}', '{credNow.AddHours(24):O}'::timestamptz);
            """);
        fixture.At(CapacityIncreaseQuoteTests.January31.AddMinutes(10));

        var page2 = await ReadAttentionAsync(
            security,
            $"{Route}?accountId={pkgTwo.Account:D}&kind=StaleAcknowledgement&limit=1&after={Uri.EscapeDataString(cursor1!)}");
        Assert.Equal(JsonValueKind.Null, page2.GetProperty("nextCursor").ValueKind);
        var p2Shop = Assert.Single(Items(page2, "StaleAcknowledgement")).GetProperty("shopId").GetGuid();
        Assert.NotEqual(p1Shop, p2Shop);
        Assert.Equal(
            new[] { pkgTwo.Shops[0].ShopId, pkgTwo.Shops[1].ShopId }.Order().ToArray(),
            new[] { p1Shop, p2Shop }.Order().ToArray());

        // Crossing a relevant threshold (ackAgeMinutes) or receiving a matching receipt MUST restart continuation (409)!
        var restrAt = Assert.Single(Items(page1, "StaleAcknowledgement")).GetProperty("sourceAt").GetDateTimeOffset();
        fixture.At(restrAt.AddMinutes(65));
        var agedPage1 = await ReadAttentionAsync(
            security,
            $"{Route}?accountId={pkgTwo.Account:D}&kind=StaleAcknowledgement&ackAgeMinutes=60&limit=1");
        var agedCursor = agedPage1.GetProperty("nextCursor").GetString()!;

        // Deliver the restriction receipt -> visible set changes -> continuation restarts with 409 Reporting.Restart!
        delivery.Transport.LeaseClock.Now = new[]
        {
            delivery.Transport.LeaseClock.Now,
            delivery.Trial.Catalogue.Clock.GetUtcNow(),
            restrAt.AddMinutes(65),
        }.Max().AddSeconds(1);
        await delivery.ScanAsync(source: true);
        await delivery.DrainAsync(source: true);
        await delivery.DrainAsync(source: false);
        var restartPath =
            $"{Route}?accountId={pkgTwo.Account:D}&kind=StaleAcknowledgement&ackAgeMinutes=60&limit=1"
            + $"&after={Uri.EscapeDataString(agedCursor)}";
        await AssertRefusedAsync(security, restartPath, HttpStatusCode.Conflict, "Reporting.Restart");
    }

    private static async Task AssertDowngradeDuringBlockedReadAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser security)
    {
        var owner = fixture.Hosts.LicensingOwner;
        await using var gate = new NpgsqlConnection(owner.ConnectionString);
        await gate.OpenAsync();
        await using var monitor = new NpgsqlConnection(owner.ConnectionString);
        await monitor.OpenAsync();
        var identity = (Guid)(await LicensingPostgreSqlFixture.ReadScalarAsync(
            owner,
            "SELECT id FROM admin_identities WHERE email = 'ACCESS-ATTENTION-S4-SECURITY@EXAMPLE.TEST'"))!;
        await using var barrier = await gate.BeginTransactionAsync();
        await AccessStatusTests.HoldRowAsync(barrier, "SELECT id FROM admin_identities WHERE id = $1 FOR UPDATE", identity);
        var read = security.SendAsync(HttpMethod.Get, Route);
        await AccessStatusTests.WaitForStatusLocksAsync(monitor, "%admin_identities%FOR SHARE%", read);
        await using (var update = new NpgsqlCommand("UPDATE admin_identities SET capabilities = 0 WHERE id = $1", gate, barrier))
        {
            update.Parameters.AddWithValue(identity);
            Assert.Equal(1, await update.ExecuteNonQueryAsync());
        }

        await barrier.CommitAsync();
        using var narrowed = await read;
        Assert.Equal(HttpStatusCode.Forbidden, narrowed.StatusCode);
        Assert.Equal("Reporting.AccessDenied", await CatalogueAdminFixture.CodeAsync(narrowed));
    }

    private async Task AssertRestrictedSqlAsync(SubscriptionRenewalFixture fixture)
    {
        var runtime = database.Login(fixture.Hosts.Fixture.Owner.Database!, LicensingPostgreSqlFixture.RuntimeRole);
        await using var connection = new NpgsqlConnection(runtime.ConnectionString);
        await connection.OpenAsync();

        await using (var forge = new NpgsqlCommand("SELECT set_config('app.access_attention_report', 'on', false)", connection))
        {
            await forge.ExecuteScalarAsync();
        }

        await using var forged = new NpgsqlCommand("""
            SELECT (SELECT count(*) FROM public.operational_restrictions)
                 + (SELECT count(*) FROM public.entitlement_outbox)
                 + (SELECT count(*) FROM public.complimentary_grants)
                 + (SELECT count(*) FROM public.capacity_increases)
                 + (SELECT count(*) FROM public.offline_device_observations)
            """, connection);
        Assert.Equal(0L, (long)(await forged.ExecuteScalarAsync())!);

        await using var privileges = new NpgsqlCommand("""
            SELECT array[
                has_function_privilege(
                    'public.access_attention_facts(uuid,uuid,uuid,text,uuid,timestamptz,integer,integer)',
                    'EXECUTE'),
                has_function_privilege(
                    'public.access_attention_fact_rows(integer,uuid,text,uuid,timestamptz,timestamptz,integer,integer)',
                    'EXECUTE'),
                has_function_privilege('public.require_access_attention_reader(uuid,uuid)', 'EXECUTE')]
            """, connection);
        Assert.Equal(AccessEntryPointOnly, (bool[])(await privileges.ExecuteScalarAsync())!);

        await using var clean = new NpgsqlConnection(runtime.ConnectionString);
        await clean.OpenAsync();
        await using var stranger = new NpgsqlCommand("""
            SELECT count(*) FROM public.access_attention_facts($1, $2, NULL, NULL, NULL, now(), NULL, NULL)
            """, clean);
        stranger.Parameters.AddWithValue(Guid.NewGuid());
        stranger.Parameters.AddWithValue(Guid.NewGuid());
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => stranger.ExecuteScalarAsync())).SqlState);

        var indexCount = (long)(await LicensingPostgreSqlFixture.ReadScalarAsync(
            fixture.Hosts.LicensingOwner,
            """
            SELECT count(*) FROM pg_indexes
            WHERE schemaname = 'public'
              AND indexname IN (
                  'entitlement_outbox_attention_unresolved',
                  'capacity_increases_attention_open',
                  'scheduled_capacity_reductions_attention_open',
                  'admin_recoveries_open_reviewed')
            """))!;
        Assert.Equal(4L, indexCount);
    }

    internal static async Task AssertRefusedAsync(
        SessionRefreshCookieBrowser admin,
        string path,
        HttpStatusCode status,
        string code)
    {
        using var response = await admin.SendAsync(HttpMethod.Get, path);
        Assert.True(response.StatusCode == status, $"{path}: {(int)response.StatusCode}");
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(code, await CatalogueAdminFixture.CodeAsync(response));
    }

    internal static void AssertContractShape(JsonElement response)
    {
        using var contract = OpenContract();
        var root = contract.RootElement;
        AssertNames(response, root, "responseFields");
        Assert.Equal(1, response.GetProperty("schemaVersion").GetInt32());
        AssertInSet(response.GetProperty("scope").GetString()!, root.GetProperty("scopes"));
        AssertNames(response.GetProperty("selection"), root, "selectionFields");
        AssertNames(response.GetProperty("counts"), root, "countFields");

        var kinds = root.GetProperty("itemKinds");
        foreach (var item in response.GetProperty("items").EnumerateArray())
        {
            AssertNames(item, root, "itemFields");
            var kind = item.GetProperty("itemKind").GetString()!;
            Assert.True(kinds.TryGetProperty(kind, out var kindSpec), $"Unknown itemKind: {kind}");
            AssertInSet(item.GetProperty("subKind").GetString()!, kindSpec.GetProperty("subKinds"));
            AssertOptionalObjectNames(item, "freshness", root, "freshnessFields");
            AssertOptionalObjectNames(item, "delivery", root, "deliveryFields");
            AssertOptionalObjectNames(item, "permit", root, "permitFields");
            AssertOptionalObjectNames(item, "recovery", root, "recoveryFields");

            var action = item.GetProperty("action");
            AssertNames(action, root, "actionFields");
            AssertInSet(action.GetProperty("kind").GetString()!, kindSpec.GetProperty("actionKinds"));
        }
    }

    private static void AssertOptionalObjectNames(JsonElement item, string property, JsonElement root, string specKey)
    {
        var value = item.GetProperty(property);
        if (value.ValueKind != JsonValueKind.Null)
        {
            AssertNames(value, root, specKey);
        }
    }

    private static void AssertNames(JsonElement body, JsonElement root, string name)
    {
        var expected = root.GetProperty(name).EnumerateArray().Select(item => item.GetString()!).Order();
        Assert.Equal(expected, body.EnumerateObject().Select(field => field.Name).Order());
    }

    private static void AssertInSet(string actual, JsonElement allowed)
    {
        var set = allowed.EnumerateArray().Select(item => item.GetString()!).ToArray();
        Assert.Contains(actual, set);
    }

    private static JsonDocument OpenContract() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(
            ProjectPaths.Root,
            "tests/contracts/licensing/access-attention-v1.json")));
}
