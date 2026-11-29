using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class P0702Tests
{
    private static readonly string[] CandidateColumns = ["id", "account_id"];

    private const string ForgeLease = """
        UPDATE public.notification_email_deliveries SET lease_token = gen_random_uuid() WHERE proof_contact_id = $1
        """;

    private const string ForgeEvent = """
        INSERT INTO public.notification_email_events (id, delivery_id, account_id, attempt, state, reason, recorded_at)
        SELECT gen_random_uuid(), id, account_id, attempts, state, 'SmtpAcknowledged', now()
        FROM public.notification_email_deliveries WHERE proof_contact_id = $1
        """;

    private const string ForgeForeignEvent = """
        INSERT INTO public.notification_email_events (id, delivery_id, account_id, attempt, state, reason, recorded_at)
        SELECT gen_random_uuid(), id, gen_random_uuid(), attempts, state, 'SmtpAcknowledged', now()
        FROM public.notification_email_deliveries WHERE proof_contact_id = $1
        """;

    /// <summary>
    /// Only the email worker scope of the delivery's own account may change a delivery or record its history, and only
    /// history for a change its own transaction made. The worker flags alone read nothing. A recorded outcome is final
    /// even for that scope.
    /// </summary>
    [Fact]
    public async Task ScopedRuntimeCannotChangeAnActiveLeaseOutsideItsAccountWorkerScope()
    {
        await using var smtp = new P0702SmtpPeer();
        var clock = new P0201Clock { Now = P0210Fixture.Start };
        await using var fixture = await FixedLeaseFixtureAsync(smtp.Port, clock);
        var contact = await ApproveStandaloneAsync(fixture);
        var delivery = DeliverAsync(fixture);
        await smtp.Received;
        var account = await ProofAccountAsync(fixture, contact);
        var runtime = database.Login(fixture.Hosts.LicensingOwner.Database!, LicensingPostgreSqlFixture.RuntimeRole);
        await using var connection = new NpgsqlConnection(runtime.ConnectionString);
        await connection.OpenAsync();
        try
        {
            await using var tx = await connection.BeginTransactionAsync();
            await ScopeAsync(connection, tx, account, worker: "");
            Assert.Equal(0, await ProbeAsync(connection, tx, ForgeLease, contact));
            Assert.Equal("42501", await RefusalAsync(connection, tx, ForgeEvent, contact));
            await ScopeAsync(connection, tx, account, worker: "on");
            Assert.Equal("42501", await RefusalAsync(connection, tx, ForgeEvent, contact));
            Assert.Equal("42501", await RefusalAsync(connection, tx, ForgeForeignEvent, contact));
            await AssertOtherScopeRefusedAsync(connection, tx, account, contact);
            await tx.RollbackAsync();
        }
        finally
        {
            smtp.Finish(true);
            await delivery;
        }

        Assert.Equal("SmtpAccepted", await ProofStateAsync(fixture, contact));
        await using var settled = await connection.BeginTransactionAsync();
        await ScopeAsync(connection, settled, account, worker: "on");
        Assert.Equal(0, await ProbeAsync(connection, settled, ForgeLease, contact));
    }

    private static async Task AssertOtherScopeRefusedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction tx,
        string account,
        Guid contact)
    {
        // The worker flags alone, without an account, neither read nor lock nor change any delivery.
        await ScopeAsync(connection, tx, "", worker: "on");
        Assert.Equal(0, await ProbeAsync(connection, tx, ForgeLease, contact));
        await using var unscoped = new NpgsqlCommand("SELECT count(*) FROM notification_email_deliveries", connection, tx);
        Assert.Equal(0L, await unscoped.ExecuteScalarAsync());

        await ScopeAsync(connection, tx, Guid.NewGuid().ToString("D"), worker: "on");
        Assert.Equal(0, await ProbeAsync(connection, tx, ForgeLease, contact));
        Assert.Equal(0, await ProbeAsync(connection, tx, ForgeEvent, contact));

        await ScopeAsync(connection, tx, account, worker: "on");
        await using var actor = new NpgsqlCommand(
            "SELECT set_config('app.provider_admin_id',gen_random_uuid()::text,true)", connection, tx);
        await actor.ExecuteNonQueryAsync();
        Assert.Equal(0, await ProbeAsync(connection, tx, ForgeLease, contact));
        Assert.Equal("42501", await RefusalAsync(connection, tx, ForgeEvent, contact));

        await using var change = new NpgsqlCommand(
            "SELECT set_config('app.billing_account_id',gen_random_uuid()::text,true)", connection, tx);
        await change.ExecuteNonQueryAsync();
        await using var hidden = new NpgsqlCommand("SELECT count(*) FROM notification_email_deliveries", connection, tx);
        Assert.Equal(0L, await hidden.ExecuteScalarAsync());
    }

    /// <summary>
    /// A worker that leased a delivery and stopped before submission loses it exactly when the lease expires; the
    /// reclaiming worker sends, and the first token can no longer move the delivery.
    /// </summary>
    [Fact]
    public async Task AbandonedPreSubmissionLeaseReclaimsAtEqualityAndFencesFirstToken()
    {
        var clock = new P0201Clock { Now = P0210Fixture.Start };
        await using var fixture = await FixedLeaseFixtureAsync(mailpit.SmtpPort, clock);
        var contact = await ApproveStandaloneAsync(fixture);
        var account = await ProofAccountAsync(fixture, contact);
        var runtime = database.Login(fixture.Hosts.LicensingOwner.Database!, LicensingPostgreSqlFixture.RuntimeRole);
        await using var connection = new NpgsqlConnection(runtime.ConnectionString);
        await connection.OpenAsync();
        var first = await LeaseAndAbandonAsync(connection, account, contact, clock.Now);
        clock.Now = clock.Now.AddSeconds(60).AddTicks(-10);
        Assert.False(await DeliverAsync(fixture));
        clock.Now = clock.Now.AddTicks(10);
        await AssertDiscoveryReturnsOnlyKeysAsync(fixture, connection, account, contact, clock.Now);
        Assert.True(await DeliverAsync(fixture));
        Assert.Equal("SmtpAccepted", await ProofStateAsync(fixture, contact));
        Assert.Equal(2, await fixture.SourceScalarAsync(
            $"SELECT attempts FROM notification_email_deliveries WHERE proof_contact_id = '{contact:D}'"));
        await using var late = await connection.BeginTransactionAsync();
        await ScopeAsync(connection, late, account, worker: "on");
        await using var fenced = new NpgsqlCommand("""
            UPDATE public.notification_email_deliveries SET state = 'Sending', lease_expires_at = $3 + interval '60 seconds'
            WHERE proof_contact_id = $1 AND lease_token = $2 AND state = 'Leased' AND lease_expires_at > $3
            """, connection, late);
        fenced.Parameters.AddWithValue(contact);
        fenced.Parameters.AddWithValue(first);
        fenced.Parameters.AddWithValue(clock.Now);
        Assert.Equal(0, await fenced.ExecuteNonQueryAsync());
    }

    /// <summary>Leases the delivery and records its history in the worker scope, as a claim does, then stops.</summary>
    private static async Task<Guid> LeaseAndAbandonAsync(
        NpgsqlConnection connection,
        string account,
        Guid contact,
        DateTimeOffset now)
    {
        await using var tx = await connection.BeginTransactionAsync();
        await ScopeAsync(connection, tx, account, worker: "on");
        await using var claim = new NpgsqlCommand("""
            UPDATE public.notification_email_deliveries SET state = 'Leased', attempts = attempts + 1, last_attempt_at = $2,
                lease_token = gen_random_uuid(), lease_expires_at = $2 + interval '60 seconds', next_attempt_at = NULL
            WHERE proof_contact_id = $1 AND state = 'Pending'
            RETURNING lease_token
            """, connection, tx);
        claim.Parameters.AddWithValue(contact);
        claim.Parameters.AddWithValue(now);
        var token = Assert.IsType<Guid>(await claim.ExecuteScalarAsync());
        await using var history = new NpgsqlCommand("""
            INSERT INTO public.notification_email_events (id, delivery_id, account_id, attempt, state, reason, recorded_at)
            SELECT gen_random_uuid(), id, account_id, attempts, state, 'Leased', $2
            FROM public.notification_email_deliveries WHERE proof_contact_id = $1
            """, connection, tx);
        history.Parameters.AddWithValue(contact);
        history.Parameters.AddWithValue(now);
        Assert.Equal(1, await history.ExecuteNonQueryAsync());
        await tx.CommitAsync();
        return token;
    }

    /// <summary>
    /// With only the worker flags, the runtime reads no delivery row; discovery returns the due delivery's id and
    /// account and nothing else, and answers nothing once an account is in scope.
    /// </summary>
    private static async Task AssertDiscoveryReturnsOnlyKeysAsync(
        P0213Fixture fixture,
        NpgsqlConnection connection,
        string account,
        Guid contact,
        DateTimeOffset now)
    {
        var delivery = Assert.IsType<Guid>(await fixture.SourceScalarAsync(
            $"SELECT id FROM notification_email_deliveries WHERE proof_contact_id = '{contact:D}'"));
        await using var tx = await connection.BeginTransactionAsync();
        await ScopeAsync(connection, tx, "", worker: "on");
        await using var rows = new NpgsqlCommand("SELECT count(*) FROM notification_email_deliveries", connection, tx);
        Assert.Equal(0L, await rows.ExecuteScalarAsync());
        await using var discover = new NpgsqlCommand(
            "SELECT * FROM due_notice_email_candidates('infinity', $1, 16)", connection, tx);
        discover.Parameters.AddWithValue(now);
        await using (var reader = await discover.ExecuteReaderAsync())
        {
            Assert.Equal(CandidateColumns, Enumerable.Range(0, reader.FieldCount).Select(reader.GetName));
            Assert.True(await reader.ReadAsync());
            Assert.Equal((delivery, Guid.Parse(account)), (reader.GetGuid(0), reader.GetGuid(1)));
            Assert.False(await reader.ReadAsync());
        }
        await ScopeAsync(connection, tx, account, worker: "on");
        await using var scoped = new NpgsqlCommand(
            "SELECT count(*) FROM due_notice_email_candidates('infinity', $1, 16)", connection, tx);
        scoped.Parameters.AddWithValue(now);
        Assert.Equal(0L, await scoped.ExecuteScalarAsync());
        await tx.RollbackAsync();
    }

    private static async Task<string> ProofAccountAsync(P0213Fixture fixture, Guid contact)
    {
        var account = await fixture.SourceScalarAsync(
            $"SELECT account_id FROM notification_email_deliveries WHERE proof_contact_id = '{contact:D}'");
        return Assert.IsType<Guid>(account).ToString("D");
    }

    private static async Task ScopeAsync(NpgsqlConnection connection, NpgsqlTransaction tx, string account, string worker)
    {
        await using var scope = new NpgsqlCommand("""
            SELECT set_config('app.billing_account_id',$1,true), set_config('app.notification_planner','on',true),
                set_config('app.notice_email_worker',$2,true)
            """, connection, tx);
        scope.Parameters.AddWithValue(account);
        scope.Parameters.AddWithValue(worker);
        await scope.ExecuteNonQueryAsync();
    }

    private static async Task<int> ProbeAsync(NpgsqlConnection connection, NpgsqlTransaction tx, string sql, Guid contact)
    {
        await using var command = new NpgsqlCommand(sql, connection, tx);
        command.Parameters.AddWithValue(contact);
        return await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> RefusalAsync(NpgsqlConnection connection, NpgsqlTransaction tx, string sql, Guid contact)
    {
        await tx.SaveAsync("probe");
        try
        {
            await ProbeAsync(connection, tx, sql, contact);
            await tx.ReleaseAsync("probe");
            return null;
        }
        catch (PostgresException error)
        {
            await tx.RollbackAsync("probe");
            return error.SqlState;
        }
    }

    /// <summary>
    /// Runs on a schema migrated only through the P07 migrations: the trigger-removal migrations after them are
    /// irreversible by design, so this downgrade never crosses one.
    /// </summary>
    [Fact]
    public async Task DowngradeRefusesToDiscardNotificationHistory()
    {
        var name = "p0702_downgrade_" + Guid.NewGuid().ToString("N");
        await database.CreateEmptyLicensingDatabaseAsync(name);
        try
        {
            var migrator = database.Login(name, LicensingPostgreSqlFixture.MigratorRole);
            var options = new DbContextOptionsBuilder<LicensingDbContext>()
                .UseNpgsql(migrator.ConnectionString)
                .UseSnakeCaseNamingConvention();
            await using var context = new LicensingDbContext(options.Options);
            var migrations = context.Database.GetService<IMigrator>();
            await migrations.MigrateAsync(P0701Tests.LastP07Migration);
            await SeedDeliveredNoticeAsync(database.Bootstrap(name));

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                migrations.MigrateAsync("20261128040001_PlanLicenseNotices"));
            Assert.Equal("55000", Assert.IsType<PostgresException>(error.GetBaseException()).SqlState);
            Assert.Equal("SmtpAccepted", await LicensingPostgreSqlFixture.ReadScalarAsync(migrator,
                "SELECT state FROM public.notification_email_deliveries"));
            Assert.Equal(3L, await LicensingPostgreSqlFixture.ReadScalarAsync(migrator,
                "SELECT count(*) FROM public.notification_email_events"));
        }
        finally
        {
            await database.DropDatabaseAsync(name);
        }
    }

    /// <summary>
    /// One delivered notice and its three history events, written by the superuser in replica mode so no job,
    /// contact or account rows are needed: the downgrade only asks whether delivery history exists.
    /// </summary>
    private static Task SeedDeliveredNoticeAsync(NpgsqlConnectionStringBuilder superuser) =>
        LicensingPostgreSqlFixture.ExecuteAsync(superuser, """
            SET session_replication_role = replica;
            INSERT INTO public.notification_email_deliveries (id, account_id, job_id, due_at, state, attempts,
                last_attempt_at, outcome_at)
            VALUES ('8f0c8c55-5c8e-4c55-9a53-0d1f2a0b7e01', '8f0c8c55-5c8e-4c55-9a53-0d1f2a0b7e02',
                '8f0c8c55-5c8e-4c55-9a53-0d1f2a0b7e03', now(), 'SmtpAccepted', 1, now(), now());
            INSERT INTO public.notification_email_events (id, delivery_id, account_id, attempt, state, reason, recorded_at)
            SELECT gen_random_uuid(), '8f0c8c55-5c8e-4c55-9a53-0d1f2a0b7e01', '8f0c8c55-5c8e-4c55-9a53-0d1f2a0b7e02', 1,
                s.state, s.reason, now()
            FROM (VALUES ('Leased', 'Leased'), ('Sending', 'Sending'), ('SmtpAccepted', 'SmtpAcknowledged')) AS s(state, reason);
            SET session_replication_role = DEFAULT;
            """);

    [Fact]
    public async Task PooledCloneHasOnlyTheScopedDeliveryPolicies()
    {
        var (runtime, _) = await database.CreateOwnerDatabaseAsync("p0702_grants_" + Guid.NewGuid().ToString("N"));
        await AssertRuntimePrivilegesAsync(runtime);
    }

    /// <summary>
    /// No SQL function claims, advances or records a delivery. The runtime discovers due deliveries only through the
    /// read-only key list, which answers nothing without the worker scope, reaches deliveries and their history only
    /// through these account-scoped policies, and may execute their shared context helper.
    /// </summary>
    internal static async Task AssertRuntimePrivilegesAsync(NpgsqlConnectionStringBuilder runtime)
    {
        Assert.Equal(0L, await LicensingPostgreSqlFixture.ReadScalarAsync(runtime, """
            SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = 'public' AND p.proname IN ('next_notice_email','advance_notice_email','record_notice_email_event')
            """));
        Assert.Equal(true, await LicensingPostgreSqlFixture.ReadScalarAsync(runtime, """
            SELECT has_function_privilege(current_user,p.oid,'EXECUTE') AND NOT p.prosecdef
                AND NOT EXISTS (SELECT FROM aclexplode(p.proacl) acl WHERE acl.grantee = 0 AND acl.privilege_type = 'EXECUTE')
            FROM pg_proc p WHERE p.oid = 'public.notification_planner_context(uuid)'::regprocedure
            """));
        Assert.Equal(true, await LicensingPostgreSqlFixture.ReadScalarAsync(runtime, """
            SELECT has_function_privilege(current_user,p.oid,'EXECUTE') AND p.prosecdef AND p.provolatile = 's'
                AND pg_get_function_result(p.oid) = 'TABLE(id uuid, account_id uuid)'
                AND NOT EXISTS (SELECT FROM aclexplode(p.proacl) acl WHERE acl.grantee = 0 AND acl.privilege_type = 'EXECUTE')
            FROM pg_proc p WHERE p.oid = 'public.due_notice_email_candidates(timestamptz,timestamptz,integer)'::regprocedure
            """));
        Assert.Equal(0L, await LicensingPostgreSqlFixture.ReadScalarAsync(runtime,
            "SELECT count(*) FROM due_notice_email_candidates('infinity', 'infinity', 16)"));
        Assert.Equal(2L, await LicensingPostgreSqlFixture.ReadScalarAsync(runtime, """
            SELECT count(*) FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relrowsecurity AND relforcerowsecurity
                AND relname IN ('notification_email_events','notification_email_deliveries')
            """));
        Assert.Equal(
            "notification_email_deliveries:enqueue_email_delivery:INSERT,"
            + "notification_email_deliveries:lease_email_delivery:UPDATE,"
            + "notification_email_deliveries:read_email_delivery:SELECT,"
            + "notification_email_events:read_email_event:SELECT,"
            + "notification_email_events:record_email_event:INSERT",
            await LicensingPostgreSqlFixture.ReadScalarAsync(runtime, """
                SELECT string_agg(tablename || ':' || policyname || ':' || cmd, ',' ORDER BY tablename, policyname)
                FROM pg_policies WHERE schemaname = 'public' AND roles = '{public}'
                    AND tablename IN ('notification_email_events','notification_email_deliveries')
                """));
    }
}
