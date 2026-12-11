using System.Net;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class MoneyReportingTests
#pragma warning restore CA1506
{
    private static readonly string[] NonFinanceRoles = ["support", "licensing-manager", "security-administrator"];
    private static readonly bool[] EntryPointOnly = [true, false, false];

    /// <summary>
    /// Only a live provider Billing grant obtains finance facts. Other grants are refused before a malformed cursor is
    /// judged; a merchant token, an ended session and a grant narrowed while the read waits on its lock all get nothing.
    /// </summary>
    [Fact]
    public async Task FinanceAuthorityIsLiveAcrossReads()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var package = await fixture.PackageAsync(1, ["Authority Branch"]);
        await PurchaseAsync(package, "Month");
        var full = Window(Instant.AddDays(-1), Instant.AddDays(1));
        using var anonymous = fixture.Hosts.Licensing.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(full)).StatusCode);
        using (var merchant = new HttpRequestMessage(HttpMethod.Get, full))
        {
            merchant.Headers.Authorization = package.Payer.Client.DefaultRequestHeaders.Authorization;
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(merchant)).StatusCode);
        }

        var delivery = fixture.Checkout.Delivery;
        using var platform = await AccessTimelineTests.SignInPlatformAsync(delivery);
        await AssertRefusedAsync(platform, full + "&after=not-a-cursor", HttpStatusCode.Forbidden, "Reporting.AccessDenied");
        foreach (var role in NonFinanceRoles)
        {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            using var admin = await AccessTimelineTests.SignInRoleAsync(delivery, platform, role, $"money-reporting-{role}@example.test");
#pragma warning restore CA2000
            await AssertRefusedAsync(admin, full + "&after=not-a-cursor", HttpStatusCode.Forbidden, "Reporting.FinanceDenied");
            await AssertRefusedAsync(admin, Route + "?from=bad", HttpStatusCode.Forbidden, "Reporting.FinanceDenied");
        }

        using var billing = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "billing",
            "money-reporting-billing@example.test");
        await AssertInvalidInputsAsync(billing, full);
        Assert.Equal("1", (await ReadReportAsync(billing, full)).GetProperty("summary").GetProperty("verifiedGross")
            .GetProperty("count").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture));
        await AssertDowngradeDuringBlockedReadAsync(fixture, billing, full);

        using var revoked = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "billing",
            "money-reporting-revoked@example.test");
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, """
            UPDATE admin_sessions SET revoked_at = created_at
            WHERE admin_id = (SELECT id FROM admin_identities WHERE email = 'MONEY-REPORTING-REVOKED@EXAMPLE.TEST')
            """);
        using var ended = await revoked.SendAsync(HttpMethod.Get, full);
        Assert.Equal(HttpStatusCode.Unauthorized, ended.StatusCode);
        await AssertRestrictedProjectionAsync(fixture);
    }

    private static async Task AssertInvalidInputsAsync(SessionRefreshCookieBrowser billing, string full)
    {
        var from = Uri.EscapeDataString("2028-01-30T00:00:00Z");
        foreach (var query in new[]
                 {
                     "?from=2028-01-30T00:00:00&to=2028-02-01T00:00:00Z&currency=INR",
                     $"?from={from}&to={from}&currency=INR",
                     $"?from={from}&to=2029-03-01T00:00:00Z&currency=INR",
                     $"?from={from}&to=2028-02-01T00:00:00Z&currency=USD",
                     $"?from={from}&to=2028-02-01T00:00:00Z&currency=INR&accountId=not-a-guid",
                 })
        {
            await AssertRefusedAsync(billing, Route + query, HttpStatusCode.BadRequest, "Reporting.InvalidFilter");
        }

        foreach (var query in new[] { "&limit=0", "&limit=101", "&after=not-a-cursor" })
        {
            await AssertRefusedAsync(billing, full + query, HttpStatusCode.BadRequest, "Reporting.InvalidPage");
        }
    }

    /// <summary>A Billing grant narrowed to Support while the read waits on the identity lock yields no money.</summary>
    private static async Task AssertDowngradeDuringBlockedReadAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser billing,
        string full)
    {
        var owner = fixture.Hosts.LicensingOwner;
        await using var gate = new NpgsqlConnection(owner.ConnectionString);
        await gate.OpenAsync();
        await using var monitor = new NpgsqlConnection(owner.ConnectionString);
        await monitor.OpenAsync();
        var identity = (Guid)(await LicensingPostgreSqlFixture.ReadScalarAsync(owner,
            "SELECT id FROM admin_identities WHERE email = 'MONEY-REPORTING-BILLING@EXAMPLE.TEST'"))!;
        await using var barrier = await gate.BeginTransactionAsync();
        await AccessStatusTests.HoldRowAsync(barrier, "SELECT id FROM admin_identities WHERE id = $1 FOR UPDATE", identity);
        var read = billing.SendAsync(HttpMethod.Get, full);
        await AccessStatusTests.WaitForStatusLocksAsync(monitor, "%admin_identities%FOR SHARE%", read);
        await using (var update = new NpgsqlCommand("UPDATE admin_identities SET capabilities = 1 WHERE id = $1", gate, barrier))
        {
            update.Parameters.AddWithValue(identity);
            Assert.Equal(1, await update.ExecuteNonQueryAsync());
        }
        await barrier.CommitAsync();
        using var narrowed = await read;
        Assert.Equal(HttpStatusCode.Forbidden, narrowed.StatusCode);
        Assert.Equal("Reporting.FinanceDenied", await CatalogueAdminFixture.CodeAsync(narrowed));
    }

    /// <summary>The runtime login reads no money rows itself, cannot forge the report switch and may run only the entry point.</summary>
    private async Task AssertRestrictedProjectionAsync(SubscriptionRenewalFixture fixture)
    {
        var runtime = database.Login(fixture.Hosts.Fixture.Owner.Database!, LicensingPostgreSqlFixture.RuntimeRole);
        await using var connection = new NpgsqlConnection(runtime.ConnectionString);
        await connection.OpenAsync();
        await using (var forge = new NpgsqlCommand("SELECT set_config('app.billing_money_report', 'on', false)", connection))
        {
            await forge.ExecuteScalarAsync();
        }

        await using var forged = new NpgsqlCommand("""
            SELECT (SELECT count(*) FROM verified_payments) + (SELECT count(*) FROM checkout_orders)
                + (SELECT count(*) FROM refund_requests) + (SELECT count(*) FROM payment_events)
            """, connection);
        Assert.Equal(0L, (long)(await forged.ExecuteScalarAsync())!);
        await using (var forgeWriter = new NpgsqlCommand("SELECT set_config('app.billing_change_writer', 'on', false)", connection))
        {
            await forgeWriter.ExecuteScalarAsync();
        }

        await using (var cursor = new NpgsqlCommand("""
            SELECT (SELECT count(*) FROM public.billing_finance_cursor) + (SELECT count(*) FROM public.billing_change_versions)
                + (SELECT count(*) FROM public.billing_actor_change_versions) + (SELECT count(*) FROM public.billing_order_actor_stamps)
            """, connection))
        {
            Assert.Equal(0L, (long)(await cursor.ExecuteScalarAsync())!);
        }

        await using (var sequence = new NpgsqlCommand("""
            SELECT has_sequence_privilege('public.billing_finance_cursor_revision_seq','SELECT, USAGE, UPDATE')
            """, connection))
        {
            Assert.False((bool)(await sequence.ExecuteScalarAsync())!);
        }

        await using var privileges = new NpgsqlCommand("""
            SELECT array[
                has_function_privilege('billing_money_facts(uuid,uuid,uuid,text,timestamptz,timestamptz,timestamptz)', 'EXECUTE'),
                has_function_privilege('billing_money_fact_rows(uuid,text,timestamptz,timestamptz,timestamptz)', 'EXECUTE'),
                has_function_privilege('require_billing_money_reader(uuid,uuid)', 'EXECUTE')]
            """, connection);
        Assert.Equal(EntryPointOnly, (bool[])(await privileges.ExecuteScalarAsync())!);
        // The switch forged above is itself a foreign context; a clean connection proves the stranger refusal alone.
        await using var clean = new NpgsqlConnection(runtime.ConnectionString);
        await clean.OpenAsync();
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var stranger = Facts(clean, Guid.NewGuid(), Guid.NewGuid());
#pragma warning restore CA2000
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => stranger.ExecuteScalarAsync())).SqlState);
        await AssertSqlAuthorityAsync(fixture, clean);
    }

    /// <summary>SQL itself re-checks the Billing bit, the whole session lifetime and every foreign context.</summary>
    private static async Task AssertSqlAuthorityAsync(SubscriptionRenewalFixture fixture, NpgsqlConnection runtime)
    {
        const string billing = "(SELECT id FROM admin_identities WHERE email = 'MONEY-REPORTING-BILLING@EXAMPLE.TEST')";
        var admin = (Guid)(await fixture.ScalarAsync($"SELECT {billing}"))!;
        var session = (Guid)(await fixture.ScalarAsync($"SELECT id FROM admin_sessions WHERE admin_id = {billing} LIMIT 1"))!;
        await using var facts = Facts(runtime, admin, session);
        await using var revision = new NpgsqlCommand($"SELECT public.billing_finance_change_revision('{admin:D}','{session:D}')", runtime);
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => revision.ExecuteScalarAsync())).SqlState);
        // Narrowed to Support during the race above.
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => facts.ExecuteScalarAsync())).SqlState);
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner,
            $"UPDATE admin_identities SET capabilities = 2 WHERE id = '{admin:D}'");
        Assert.IsType<long>(await revision.ExecuteScalarAsync());
        await AssertSessionLifetimeAsync(fixture, runtime, admin, session);
        await AssertForeignContextsAsync(runtime, admin, session);
    }

    private static async Task AssertRefusedAsync(SessionRefreshCookieBrowser admin, string path, HttpStatusCode status, string code)
    {
        using var response = await admin.SendAsync(HttpMethod.Get, path);
        Assert.True(response.StatusCode == status, $"{path}: {(int)response.StatusCode}");
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(code, await CatalogueAdminFixture.CodeAsync(response));
    }

    /// <summary>One report read on the runtime login; it returns the selected fact count.</summary>
    private static NpgsqlCommand Facts(NpgsqlConnection runtime, Guid admin, Guid session)
    {
        var command = new NpgsqlCommand("""
            SELECT count(*) FROM public.billing_money_facts($1, $2, NULL, 'INR', now() - interval '400 days',
                now() + interval '1 day', now())
            """, runtime);
        command.Parameters.AddWithValue(admin);
        command.Parameters.AddWithValue(session);
        return command;
    }
}
