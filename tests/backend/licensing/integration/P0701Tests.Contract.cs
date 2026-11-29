using System.Text.Json;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class P0701Tests
{
    /// <summary>
    /// The last P07 migration. The schema contract and its rollback replay stop here: the trigger-removal migrations
    /// after it are irreversible by design, so a rollback must never cross them.
    /// </summary>
    internal const string LastP07Migration = "20261129040000_AccessAttention";

    [Fact]
    public void LicenseNoticesContractV1MatchesWireVocabulariesPathsAndTimeVectors()
    {
        var path = Path.Combine(ProjectPaths.Root, "tests/contracts/licensing/license-notices-v1.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;

        Assert.Equal("license-notices", root.GetProperty("contract").GetString());
        Assert.Equal(LicenseNoticesV1.SchemaVersion, root.GetProperty("version").GetInt32());
        AssertActionsAndVocabularies(root);
        AssertForbiddenOperationalAndContactFields(root);
        AssertContractTimeVectors(root.GetProperty("timeVectors"));
        var shapes = root.GetProperty("actions").GetProperty("recipientAuthority").GetProperty("requestShapes");
        Assert.True(shapes.GetProperty("account").GetProperty("namedActorsRequired").GetBoolean());
        Assert.Empty(shapes.GetProperty("shop").GetProperty("actorIds").EnumerateArray());
        AssertRecipientAuthorityResponseValidation();
    }

    [Fact]
    public async Task FreshSchemaMigrationEnforcesRlsProductionGrantsDiscoveryIsolationAndRollbackReplay()
    {
        var dbName = "p0701_fresh_" + Guid.NewGuid().ToString("N");
        await database.CreateEmptyLicensingDatabaseAsync(dbName);
        var migrator = database.Login(dbName, LicensingPostgreSqlFixture.MigratorRole);
        var runtime = database.Login(dbName, LicensingPostgreSqlFixture.RuntimeRole);
        await ApplyFreshMigrationAndProductionGrantsAsync(dbName, migrator);

        await AssertForcedRlsAndUniqueIndexesAsync(migrator);
        var (accountId, ownerId) = await P0209Fixture.SeedAccountAsync(database.Bootstrap(dbName));
        await AssertRuntimeRlsAndImmutabilityAsync(runtime, accountId, ownerId);
        await AssertDiscoveryIsolationAcrossScopesAsync(database.Bootstrap(dbName), runtime, accountId);
        await AssertPlannerMemberContextAsync(runtime, accountId, ownerId);
        await AssertRollbackAndReplayAsync(migrator);
        await MigrateToLatestWithProductionGrantsAsync(migrator);
        await P0702Tests.AssertRuntimePrivilegesAsync(runtime);
    }

    private static void AssertActionsAndVocabularies(JsonElement root)
    {
        var actions = root.GetProperty("actions");
        Assert.Equal(LicenseNoticesV1.ShopRead, actions.GetProperty("shopRead").GetProperty("action").GetString());
        Assert.True(MerchantBillingDelegationV1.IsActorScoped(LicenseNoticesV1.ShopRead));
        Assert.Equal(LicenseNoticesV1.AccountRead, actions.GetProperty("accountRead").GetProperty("action").GetString());
        Assert.False(MerchantBillingDelegationV1.IsActorScoped(LicenseNoticesV1.AccountRead));
        Assert.True(BillingAccountRules.Allows(BillingAccountRole.Owner, LicenseNoticesV1.AccountRead));
        Assert.True(BillingAccountRules.Allows(BillingAccountRole.Manager, LicenseNoticesV1.AccountRead));
        Assert.Equal(LicenseNoticesV1.RecipientAuthorityPath, actions.GetProperty("recipientAuthority").GetProperty("path").GetString());
        Assert.Equal(LicenseNoticesV1.ProofHeader, actions.GetProperty("recipientAuthority").GetProperty("proofHeader").GetString());

        var vocab = root.GetProperty("vocabularies");
        AssertStringSet(LicenseNoticesV1.SuppressionReasons, vocab.GetProperty("suppressionReasons"));
        AssertStringSet(LicenseNoticesV1.ScopeKinds, vocab.GetProperty("scopeKinds"));
        AssertStringSet(LicenseNoticesV1.Audiences, vocab.GetProperty("audiences"));
        AssertStringSet(LicenseNoticesV1.Purposes, vocab.GetProperty("purposes"));
        AssertStringSet(LicenseNoticesV1.SourceKinds, vocab.GetProperty("sourceKinds"));
        AssertStringSet(LicenseNoticesV1.Thresholds, vocab.GetProperty("thresholds"));
        AssertStringSet(LicenseNoticesV1.Channels, vocab.GetProperty("channels"));
        AssertStringSet(LicenseNoticesV1.Statuses, vocab.GetProperty("statuses"));
        AssertStringSet(LicenseNoticesV1.GuidanceCodes, vocab.GetProperty("guidanceCodes"));
        AssertStringSet(LicenseNoticesV1.SupportedLocales, vocab.GetProperty("supportedLocales"));
    }

    private static void AssertForbiddenOperationalAndContactFields(JsonElement root)
    {
        var sampleShop = new ShopLicenseNoticeItemV1(
            Guid.NewGuid(), Guid.NewGuid(), LicenseNoticesV1.PurposeTrialReminder, LicenseNoticesV1.ThresholdTrialMinus3Days,
            "Active", LicenseNoticesV1.GuidanceTrialEnding, "notice.trial.minus3",
            P0209Fixture.Utc("2028-02-12T04:30:00Z"), P0209Fixture.Utc("2028-02-15T04:30:00Z"), BillingCalendar.Zone, "en-IN", "North Shop");
        using var serializedShop = JsonDocument.Parse(JsonSerializer.Serialize(sampleShop));
        foreach (var forbidden in root.GetProperty("forbiddenOperationalFields").EnumerateArray())
            Assert.False(serializedShop.RootElement.TryGetProperty(forbidden.GetString()!, out _));

        var sampleContact = new BillingContactV1(
            Guid.NewGuid(), Guid.NewGuid(), null, "***@example.test", "en-IN",
            P0209Fixture.Utc("2028-02-01T04:30:00Z"), null, null, null, 1, false);
        using var serializedContact = JsonDocument.Parse(JsonSerializer.Serialize(sampleContact));
        foreach (var forbidden in root.GetProperty("forbiddenContactFields").EnumerateArray())
            Assert.False(serializedContact.RootElement.TryGetProperty(forbidden.GetString()!, out _));

        var sampleActor = new NoticeRecipientActorV1(Guid.NewGuid(), true, false, null, true, "en-IN", "Staff", 1);
        using var serializedActor = JsonDocument.Parse(JsonSerializer.Serialize(sampleActor));
        foreach (var forbidden in root.GetProperty("forbiddenAuthorityWireFields").EnumerateArray())
            Assert.False(serializedActor.RootElement.TryGetProperty(forbidden.GetString()!, out _));
    }

    private static void AssertContractTimeVectors(JsonElement vectors)
    {
        var trialEnd = vectors.GetProperty("trialEnd").GetDateTimeOffset();
        var trialFacts = new SubscriptionAccessFacts(trialEnd.AddDays(-14), trialEnd, TermEvidenceState.Complete, SubscriptionBasis.Trial);
        Assert.Equal(
            [
                (LicenseNoticesV1.ThresholdTrialMinus3Days, vectors.GetProperty("trialMinus3Days").GetDateTimeOffset()),
                (LicenseNoticesV1.ThresholdTrialMinus1Day, vectors.GetProperty("trialMinus1Day").GetDateTimeOffset()),
            ],
            NotificationSchedulePolicy.PlanThresholds(trialFacts, trialEnd.AddDays(-14), false, false).Select(i => (i.Threshold, i.DueAt)).ToArray());

        var paidEnd = vectors.GetProperty("paidTermEnd").GetDateTimeOffset();
        var anchor = new BillingAnchor(new DateTime(2028, 1, 31, 10, 0, 0, DateTimeKind.Unspecified), BillingCalendar.Zone, BillingPeriod.Month);
        var paidFacts = new SubscriptionAccessFacts(BillingCalendar.TryBoundary(anchor, 0)!.Value, paidEnd, TermEvidenceState.Complete, SubscriptionBasis.Paid, anchor, 0);
        Assert.Equal(
            [
                (LicenseNoticesV1.ThresholdPaidMinus7Days, vectors.GetProperty("paidMinus7Days").GetDateTimeOffset()),
                (LicenseNoticesV1.ThresholdPaidMinus1Day, vectors.GetProperty("paidMinus1Day").GetDateTimeOffset()),
                (LicenseNoticesV1.ThresholdGraceStart, vectors.GetProperty("graceStart").GetDateTimeOffset()),
                (LicenseNoticesV1.ThresholdGraceMinus1Day, vectors.GetProperty("graceMinus1Day").GetDateTimeOffset()),
                (LicenseNoticesV1.ThresholdGraceExpiry, vectors.GetProperty("graceExpiry").GetDateTimeOffset()),
            ],
            NotificationSchedulePolicy.PlanThresholds(paidFacts, paidFacts.StartsAt, false, false).Select(i => (i.Threshold, i.DueAt)).ToArray());
    }

    private static void AssertRecipientAuthorityResponseValidation()
    {
        var accountId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var affiliationId = Guid.NewGuid();
        var user1 = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var user2 = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var now = P0209Fixture.Utc("2028-02-01T04:30:00Z");

        var actorReq = new NoticeRecipientAuthorityRequestV1(1, Guid.NewGuid(), now.AddSeconds(15), accountId, null, null, [user1], null, 10);
        var unsolicitedActor = new NoticeRecipientAuthorityResponseV1(
            1, actorReq.Challenge, accountId, null, null, true, now,
            [new NoticeRecipientActorV1(user2, true, true, "u2@example.test", false, "en-IN", null, null)], [], null);
        Assert.False(unsolicitedActor.IsValid(actorReq));

        var shopReq = new NoticeRecipientAuthorityRequestV1(1, Guid.NewGuid(), now.AddSeconds(15), accountId, affiliationId, shopId, [], user1, 1);
        Assert.True(shopReq.IsValid());
        Assert.True(actorReq.IsValid());
        Assert.False((shopReq with { ActorIds = [user1] }).IsValid());
        var staffWithEmail = new NoticeRecipientAuthorityResponseV1(
            1, shopReq.Challenge, accountId, shopId, affiliationId, true, now, [],
            [new NoticeRecipientActorV1(user2, true, true, "staff@example.test", false, "en-IN", "Staff", 1)], null);
        Assert.False(staffWithEmail.IsValid(shopReq));

        var mismatchedWithRoster = new NoticeRecipientAuthorityResponseV1(
            1, shopReq.Challenge, accountId, shopId, affiliationId, false, now, [],
            [new NoticeRecipientActorV1(user2, true, true, null, false, "en-IN", "Staff", 1)], null);
        Assert.False(mismatchedWithRoster.IsValid(shopReq));

        var nonProgressCursor = new NoticeRecipientAuthorityResponseV1(
            1, shopReq.Challenge, accountId, shopId, affiliationId, true, now, [],
            [new NoticeRecipientActorV1(user1, true, true, null, false, "en-IN", "Staff", 1)], user1);
        Assert.False(nonProgressCursor.IsValid(shopReq));

        var oversizedPage = new NoticeRecipientAuthorityResponseV1(
            1, shopReq.Challenge, accountId, shopId, affiliationId, true, now, [],
            [
                new NoticeRecipientActorV1(user2, true, true, null, false, "en-IN", "Staff", 1),
                new NoticeRecipientActorV1(Guid.Parse("00000000-0000-0000-0000-000000000003"), true, true, null, false, "en-IN", "Staff", 1),
            ],
            null);
        Assert.False(oversizedPage.IsValid(shopReq));

        var validPage = new NoticeRecipientAuthorityResponseV1(
            1, shopReq.Challenge, accountId, shopId, affiliationId, true, now, [],
            [new NoticeRecipientActorV1(user2, true, true, null, false, "en-IN", "Staff", 1)], user2);
        Assert.True(validPage.IsValid(shopReq));
    }

    private async Task ApplyFreshMigrationAndProductionGrantsAsync(string dbName, NpgsqlConnectionStringBuilder migrator)
    {
        await LicensingPostgreSqlFixture.ExecuteAsync(database.Bootstrap(), $"""
            REVOKE ALL ON DATABASE "{dbName}" FROM PUBLIC;
            GRANT CONNECT ON DATABASE "{dbName}" TO licensing_runtime;
            """);
        var options = new DbContextOptionsBuilder<LicensingDbContext>()
            .UseNpgsql(migrator.ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        await using (var context = new LicensingDbContext(options))
        {
            await context.Database.GetService<IMigrator>().MigrateAsync(LastP07Migration);
            Assert.False(context.Database.HasPendingModelChanges());
        }

        await LicensingPostgreSqlFixture.ExecuteAsync(migrator, ProductionGrants);
    }

    /// <summary>
    /// Notice email delivery privileges are checked on the latest schema, after the rollback replay: the migration that
    /// moved delivery into the application comes after the P07 migrations and cannot be reverted.
    /// </summary>
    private static async Task MigrateToLatestWithProductionGrantsAsync(NpgsqlConnectionStringBuilder migrator)
    {
        var options = new DbContextOptionsBuilder<LicensingDbContext>()
            .UseNpgsql(migrator.ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        await using (var context = new LicensingDbContext(options))
            await context.Database.MigrateAsync();
        await LicensingPostgreSqlFixture.ExecuteAsync(migrator, ProductionGrants + DeliveryCandidateGrant);
    }

    private const string DeliveryCandidateGrant = """

            GRANT EXECUTE ON FUNCTION public.due_notice_email_candidates(timestamptz, timestamptz, integer) TO licensing_runtime;
            """;

    private const string ProductionGrants = """
            REVOKE ALL ON SCHEMA public FROM PUBLIC;
            REVOKE ALL ON SCHEMA public FROM licensing_runtime;
            GRANT USAGE ON SCHEMA public TO licensing_runtime;
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO licensing_runtime;
            GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO licensing_runtime;
            GRANT EXECUTE ON FUNCTION public.notification_planner_context(uuid) TO licensing_runtime;
            GRANT EXECUTE ON FUNCTION public.due_notification_planning(timestamptz, uuid, integer) TO licensing_runtime;
            GRANT EXECUTE ON FUNCTION public.account_notification_billing_members(uuid, uuid, integer) TO licensing_runtime;
            GRANT EXECUTE ON FUNCTION public.billing_money_facts(uuid, uuid, uuid, text, timestamptz, timestamptz, timestamptz)
                TO licensing_runtime;
            GRANT EXECUTE ON FUNCTION public.finance_attention_facts(uuid, uuid, uuid, text, timestamptz, text, interval)
                TO licensing_runtime;
            GRANT EXECUTE ON FUNCTION public.access_attention_facts(uuid, uuid, uuid, text, uuid, timestamptz, integer, integer)
                TO licensing_runtime;
            """;

    private static async Task AssertForcedRlsAndUniqueIndexesAsync(NpgsqlConnectionStringBuilder migrator)
    {
        await using var conn = new NpgsqlConnection(migrator.ConnectionString);
        await conn.OpenAsync();
        await using var rls = new NpgsqlCommand("""
            SELECT count(*)
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public'
              AND c.relname IN ('notification_jobs', 'billing_notice_contacts', 'billing_notice_contact_events',
                  'billing_notice_contact_operations', 'notification_channel_additions')
              AND c.relrowsecurity
              AND c.relforcerowsecurity
            """, conn);
        Assert.Equal(5L, (long)(await rls.ExecuteScalarAsync())!);

        await using var idx = new NpgsqlCommand("""
            SELECT count(*)
            FROM pg_indexes
            WHERE schemaname = 'public'
              AND tablename = 'notification_jobs'
              AND indexname IN ('ux_notification_jobs_semantic_key', 'ux_notification_jobs_email_destination')
            """, conn);
        Assert.Equal(2L, (long)(await idx.ExecuteScalarAsync())!);
    }

    private static async Task AssertRuntimeRlsAndImmutabilityAsync(
        NpgsqlConnectionStringBuilder runtime,
        Guid accountId,
        Guid ownerId)
    {
        var jobId = Guid.NewGuid();
        var dueAt = P0209Fixture.Utc("2028-02-22T04:30:00Z");
        await using var rt = new NpgsqlConnection(runtime.ConnectionString);
        await rt.OpenAsync();

        var unscopedInsert = await Assert.ThrowsAsync<PostgresException>(() => InsertRawJobAsync(rt, null, jobId, accountId, ownerId, dueAt));
        Assert.Equal("42501", unscopedInsert.SqlState);

        await using (var tx = await rt.BeginTransactionAsync())
        {
            await SetScopeGucAsync(rt, tx, "app.billing_account_id", accountId.ToString("D"));
            Assert.Equal(1, await InsertRawJobAsync(rt, tx, jobId, accountId, ownerId, dueAt));
            await tx.CommitAsync();
        }

        await using (var unscopedRead = new NpgsqlCommand("SELECT count(*) FROM public.notification_jobs", rt))
            Assert.Equal(0L, (long)(await unscopedRead.ExecuteScalarAsync())!);

        await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var truncate = new NpgsqlCommand("TRUNCATE public.notification_jobs", rt);
            await truncate.ExecuteNonQueryAsync();
        });

        await using (var tx = await rt.BeginTransactionAsync())
        {
            await SetScopeGucAsync(rt, tx, "app.billing_account_id", accountId.ToString("D"));
            await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await using var upd = new NpgsqlCommand("UPDATE public.notification_jobs SET status = 'Scheduled' WHERE id = $1", rt, tx);
                upd.Parameters.AddWithValue(jobId);
                await upd.ExecuteNonQueryAsync();
            });
            await tx.RollbackAsync();
        }
    }

    private static async Task AssertRollbackAndReplayAsync(NpgsqlConnectionStringBuilder migrator)
    {
        var options = new DbContextOptionsBuilder<LicensingDbContext>()
            .UseNpgsql(migrator.ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        await using var context = new LicensingDbContext(options);
        var migratorService = context.Database.GetService<IMigrator>();
        await migratorService.MigrateAsync("20261127074702_Baseline");
        Assert.Equal(DBNull.Value, await LicensingPostgreSqlFixture.ReadScalarAsync(migrator, "SELECT to_regclass('public.notification_jobs')::text"));
        Assert.Equal(DBNull.Value, await LicensingPostgreSqlFixture.ReadScalarAsync(migrator, "SELECT to_regclass('public.billing_notice_contact_operations')::text"));

        await migratorService.MigrateAsync(LastP07Migration);
        Assert.Equal("notification_jobs", await LicensingPostgreSqlFixture.ReadScalarAsync(migrator, "SELECT to_regclass('public.notification_jobs')::text"));
        Assert.Equal("billing_notice_contact_operations", await LicensingPostgreSqlFixture.ReadScalarAsync(migrator, "SELECT to_regclass('public.billing_notice_contact_operations')::text"));
    }

    private static async Task<int> InsertRawJobAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        Guid jobId,
        Guid accountId,
        Guid ownerId,
        DateTimeOffset dueAt)
    {
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO public.notification_jobs (
                id, account_id, scope_kind, scope_id, recipient_key, recipient_user_id,
                audience, purpose, source_kind, source_id, source_revision, threshold,
                due_at, effective_deadline_at, time_zone, locale, allowed_channels,
                status, template_key, template_arguments, planned_at, created_at)
            VALUES (
                $1, $2, 'Account', $2, $3, $4,
                'CommercialBillingRole', 'PaidRenewalReminder', 'Paid', $5, 'v1:rev', 'PaidMinus7Days',
                $6, $7, 'Asia/Kolkata', 'en-IN', ARRAY['InApp']::text[],
                'Scheduled', 'notice.paid.minus7', '{}'::jsonb, $6, $6)
            """, conn, tx);
        cmd.Parameters.AddWithValue(jobId);
        cmd.Parameters.AddWithValue(accountId);
        cmd.Parameters.AddWithValue($"user:{ownerId:D}");
        cmd.Parameters.AddWithValue(ownerId);
        cmd.Parameters.AddWithValue(Guid.NewGuid());
        cmd.Parameters.AddWithValue(dueAt);
        cmd.Parameters.AddWithValue(dueAt.AddDays(7));
        return await cmd.ExecuteNonQueryAsync();
    }

    private static void AssertStringSet(string[] expected, JsonElement actual) =>
        Assert.Equal(expected, actual.EnumerateArray().Select(item => item.GetString()!).ToArray());
}
