using System.Net;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class MoneyReportingTests
{
    /// <summary>
    /// Session created, MFA and last-seen offsets from trusted credential time, and whether SQL may still read money:
    /// live ten minutes after MFA, idle for 31 minutes, past the 12-hour absolute end, MFA in the future, restored.
    /// </summary>
    private static readonly (string Created, string Mfa, string LastSeen, bool Allowed)[] SessionWindows =
    [
        ("-10 minutes", "-10 minutes", "0", true),
        ("-1 hour", "-1 hour", "-31 minutes", false),
        ("-12 hours -1 second", "-12 hours -1 second", "0", false),
        ("-1 minute", "1 minute", "0", false),
        ("-1 minute", "-1 minute", "0", true),
    ];

    private const string Scope = "11111111-1111-4111-8111-111111111111";

    /// <summary>Request, payment, worker, account and report contexts the money read must never run inside.</summary>
    private static readonly (string Setting, string Value)[] ForeignContexts =
    [
        ("app.billing_account_id", Scope), ("app.provider_admin_id", Scope), ("app.provider_session_id", Scope),
        ("app.manual_session_id", Scope), ("app.manual_receipt_id", Scope), ("app.affiliation_shop_id", Scope),
        ("app.gateway_account", "acct"), ("app.notification_planner", "on"), ("app.notice_email_worker", "on"),
        ("app.billing_money_report", "on"),
    ];

    /// <summary>The SQL entry point applies the MFA start, idle and absolute windows itself, never the report cutoff.</summary>
    private static async Task AssertSessionLifetimeAsync(
        SubscriptionRenewalFixture fixture,
        NpgsqlConnection runtime,
        Guid admin,
        Guid session)
    {
        await using var facts = Facts(runtime, admin, session);
        foreach (var (created, mfa, lastSeen, allowed) in SessionWindows)
        {
            await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
                UPDATE admin_sessions SET created_at = c + interval '{created}', mfa_verified_at = c + interval '{mfa}',
                    last_seen_at = c + interval '{lastSeen}'
                FROM (SELECT public.refund_credential_now() AS c) n WHERE id = '{session:D}'
                """);
            var name = $"created {created}, MFA {mfa}, last seen {lastSeen}";
            if (allowed)
            {
                Assert.IsType<long>(await facts.ExecuteScalarAsync());
            }
            else
            {
                Assert.True((await Assert.ThrowsAsync<PostgresException>(() => facts.ExecuteScalarAsync())).SqlState == "42501", name);
            }
        }
    }

    /// <summary>Each foreign context alone is refused; the same live session in a clean transaction reads.</summary>
    private static async Task AssertForeignContextsAsync(NpgsqlConnection runtime, Guid admin, Guid session)
    {
        foreach (var (setting, value) in ForeignContexts)
        {
            await using var transaction = await runtime.BeginTransactionAsync();
            await using (var scope = new NpgsqlCommand("SELECT set_config($1, $2, true)", runtime, transaction))
            {
                scope.Parameters.AddWithValue(setting);
                scope.Parameters.AddWithValue(value);
                await scope.ExecuteScalarAsync();
            }
            await using var facts = Facts(runtime, admin, session);
            facts.Transaction = transaction;
            Assert.True((await Assert.ThrowsAsync<PostgresException>(() => facts.ExecuteScalarAsync())).SqlState == "42501", setting);
            await transaction.RollbackAsync();
        }
        await using var clean = Facts(runtime, admin, session);
        Assert.IsType<long>(await clean.ExecuteScalarAsync());
    }

    /// <summary>
    /// A read that is waiting on the facts when the session passes its absolute end returns no money, although its
    /// 15-minute access token is still valid.
    /// </summary>
    [Fact]
    public async Task ReadCrossingSessionEndReturnsNoMoney()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var package = await fixture.PackageAsync(1, ["Crossing Branch"]);
        await PurchaseAsync(package, "Month");
        using var billing = await SeededBillingAsync(fixture);
        var full = Window(Instant.AddDays(-1), Instant.AddDays(1));
        Assert.Single(Items(await ReadReportAsync(billing, full), "Receipt"));
        var owner = fixture.Hosts.LicensingOwner;
        // Signed in long ago: the absolute end falls one minute from now, well inside the access token's lifetime.
        await LicensingPostgreSqlFixture.ExecuteAsync(owner, $"""
            UPDATE admin_sessions SET created_at = public.refund_credential_now() - interval '11 hours 59 minutes'
            WHERE revoked_at IS NULL AND admin_id = (SELECT id FROM admin_identities WHERE email = upper('{AuditHistoryTests.Invitee}'))
            """);
        await using var gate = new NpgsqlConnection(owner.ConnectionString);
        await gate.OpenAsync();
        await using var monitor = new NpgsqlConnection(owner.ConnectionString);
        await monitor.OpenAsync();
        await using var barrier = await gate.BeginTransactionAsync();
        await using (var hold = new NpgsqlCommand("LOCK TABLE public.refund_observations IN ACCESS EXCLUSIVE MODE", gate, barrier))
        {
            await hold.ExecuteNonQueryAsync();
        }

        var read = billing.SendAsync(HttpMethod.Get, full);
        await AccessStatusTests.WaitForStatusLocksAsync(monitor, "%billing_money_facts%", read);
        fixture.Checkout.Trial.Catalogue.Clock.Advance(TimeSpan.FromMinutes(2));
        await barrier.CommitAsync();
        using var ended = await read;
        Assert.Equal(HttpStatusCode.Unauthorized, ended.StatusCode);
        Assert.Equal("Admin.SessionEnded", await CatalogueAdminFixture.CodeAsync(ended));
        Assert.Equal("no-store", ended.Headers.CacheControl?.ToString());
    }
}
