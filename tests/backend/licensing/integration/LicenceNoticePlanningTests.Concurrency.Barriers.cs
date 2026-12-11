using System.Collections.Concurrent;
using System.Diagnostics;
using Intelibill.Domain.Enums;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class LicenceNoticePlanningTests
{
    private static async Task<int[]> RunTwoPlannerRaceWithRollbackAsync(
        SubscriptionRenewalFixture paid,
        SubscriptionRenewalFixture.Package package)
    {
        var payerMembershipId = (Guid)(await LicensingPostgreSqlFixture.ReadScalarAsync(
            paid.Hosts.LicensingOwner,
            $"SELECT id FROM public.billing_account_members WHERE account_id = '{package.Account:D}' AND " +
            $"merchant_user_id = '{package.Payer.UserId:D}'"))!;
        await using var gate = new NpgsqlConnection(paid.Hosts.LicensingOwner.ConnectionString);
        await gate.OpenAsync();
        await using var monitor = new NpgsqlConnection(paid.Hosts.LicensingOwner.ConnectionString);
        await monitor.OpenAsync();

        await using var barrier = await gate.BeginTransactionAsync();
        await HoldMemberRowAsync(barrier, payerMembershipId);
        var pass1 = RunPlannerPassAsync(paid.Hosts.Licensing.Services);
        var pass2 = RunPlannerPassAsync(paid.Hosts.Licensing.Services);
        var observedPids = await WaitForTwoConcurrentBackendsAsync(monitor, pass1, pass2);

        await InsertAndRollbackProbeJobAsync(paid.Hosts.LicensingOwner, package.Account, package.Payer.UserId);
        await barrier.RollbackAsync();

        var results = await Task.WhenAll(pass1, pass2);
        Assert.Equal(25, results[0].Inserted + results[1].Inserted);
        Assert.Equal(25, results[0].SkippedDuplicate + results[1].SkippedDuplicate);
        return observedPids;
    }

    private static async Task AssertReplayHeartbeatAndFreshScopeInvarianceAsync(
        SubscriptionRenewalFixture paid,
        SubscriptionRenewalFixture.Package package,
        Dictionary<Guid, DateTimeOffset> baselineRows)
    {
        await LicensingPostgreSqlFixture.ExecuteAsync(
            paid.Checkout.Delivery.MerchantDb,
            $"UPDATE users SET language = 'ta-IN' WHERE id = '{package.Payer.UserId:D}'");
        var replay = await RunPlannerPassAsync(paid.Hosts.Licensing.Services);
        Assert.Equal(0, replay.Inserted);
        Assert.Equal(25, replay.SkippedDuplicate);
        Assert.Equal(baselineRows, await ReadAllJobIdsAndCreatedAtAsync(paid.Hosts.LicensingOwner, package.Account));

        await using (var scope = paid.Hosts.Licensing.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LicensingDbContext>();
            var publisher = scope.ServiceProvider.GetRequiredService<IEntitlementPublisher>();
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync(
                $"SELECT set_config('app.billing_account_id', {package.Account.ToString("D")}, true)");
            await publisher.PublishAsync(package.Account, package.Shops[0].ShopId, CancellationToken.None);
            await tx.CommitAsync();
        }

        Assert.Equal(0, (await RunPlannerPassAsync(paid.Hosts.Licensing.Services)).Inserted);
        await using (var freshScope = paid.Hosts.Licensing.Services.CreateAsyncScope())
        {
            var fresh = await freshScope.ServiceProvider.GetRequiredService<NotificationPlanner>().PlanAllDueAsync(CancellationToken.None);
            Assert.Equal(0, fresh.Inserted);
            Assert.Equal(25, fresh.SkippedDuplicate);
        }

        Assert.Equal(baselineRows, await ReadAllJobIdsAndCreatedAtAsync(paid.Hosts.LicensingOwner, package.Account));
    }

    private static async Task InsertAndRollbackProbeJobAsync(NpgsqlConnectionStringBuilder settings, Guid accountId, Guid userId)
    {
        await using var conn = new NpgsqlConnection(settings.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO public.notification_jobs (
                id, account_id, scope_kind, scope_id, recipient_key, recipient_user_id,
                audience, purpose, source_kind, source_id, source_revision, threshold,
                due_at, effective_deadline_at, time_zone, locale, allowed_channels,
                status, template_key, template_arguments, planned_at, created_at)
            VALUES (
                $1, $2, 'Account', $2, $3, $4,
                'CommercialBillingRole', 'PaidRenewalReminder', 'Paid', $5, 'v1:rolledback', 'PaidMinus7Days',
                $6, $7, 'Asia/Kolkata', 'en-IN', ARRAY['InApp']::text[],
                'Scheduled', 'notice.paid.minus7', '{}'::jsonb, $6, $6)
            """, conn, tx);
        cmd.Parameters.AddWithValue(Guid.NewGuid());
        cmd.Parameters.AddWithValue(accountId);
        cmd.Parameters.AddWithValue($"user:{userId:D}");
        cmd.Parameters.AddWithValue(userId);
        cmd.Parameters.AddWithValue(Guid.NewGuid());
        cmd.Parameters.AddWithValue(Utc("2028-02-22T04:30:00Z"));
        cmd.Parameters.AddWithValue(Utc("2028-02-29T04:30:00Z"));
        Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        await tx.RollbackAsync();
    }

    private static async Task HoldMemberRowAsync(NpgsqlTransaction barrier, Guid membershipId)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT id FROM billing_account_members WHERE id = $1 FOR NO KEY UPDATE",
            barrier.Connection,
            barrier);
        cmd.Parameters.AddWithValue(membershipId);
        Assert.Equal(membershipId, await cmd.ExecuteScalarAsync());
    }

    private static async Task CommitMemberRemovalAsync(NpgsqlConnection gate, NpgsqlTransaction barrier, Guid membershipId)
    {
        await using var remove = new NpgsqlCommand(
            "UPDATE billing_account_members SET status = $2, revision = revision + 1 WHERE id = $1",
            gate,
            barrier);
        remove.Parameters.AddWithValue(membershipId);
        remove.Parameters.AddWithValue((int)BillingAccountMemberStatus.Removed);
        Assert.Equal(1, await remove.ExecuteNonQueryAsync());
        await barrier.CommitAsync();
    }

    private static async Task WaitForMemberShareLockAsync(NpgsqlConnection monitor, Task<NotificationPassResult> pass)
    {
        await using var sql = new NpgsqlCommand("""
            SELECT count(*)
            FROM pg_stat_activity
            WHERE datname = current_database()
              AND usename = 'licensing_runtime'
              AND wait_event_type = 'Lock'
              AND query LIKE '%billing_account_members%FOR SHARE%'
            """, monitor);
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(15))
        {
            if ((long)(await sql.ExecuteScalarAsync())! >= 1L)
            {
                return;
            }

            Assert.False(pass.IsCompleted, "Planner finished before waiting on billing_account_members FOR SHARE.");
            await Task.Delay(15);
        }

        Assert.Fail("Timed out waiting for planner FOR SHARE lock on billing_account_members.");
    }

    private static async Task<int[]> WaitForTwoConcurrentBackendsAsync(
        NpgsqlConnection monitor,
        Task<NotificationPassResult> pass1,
        Task<NotificationPassResult> pass2)
    {
        await using var sql = new NpgsqlCommand("""
            SELECT pid
            FROM pg_stat_activity
            WHERE datname = current_database()
              AND usename = 'licensing_runtime'
              AND wait_event_type = 'Lock'
              AND query LIKE '%billing_account_members%FOR SHARE%'
            ORDER BY pid
            """, monitor);
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(15))
        {
            var pids = new List<int>();
            await using (var reader = await sql.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    pids.Add(reader.GetInt32(0));
                }
            }

            if (pids.Count >= 2)
            {
                return [.. pids];
            }

            Assert.False(pass1.IsCompleted && pass2.IsCompleted, "Both planners completed before lock overlap was observed.");
            await Task.Delay(15);
        }

        Assert.Fail("Expected two distinct PostgreSQL backend PIDs waiting concurrently on billing_account_members FOR SHARE.");
        return [];
    }

    private static async Task<Dictionary<Guid, DateTimeOffset>> ReadAllJobIdsAndCreatedAtAsync(
        NpgsqlConnectionStringBuilder settings,
        Guid accountId)
    {
        await using var conn = new NpgsqlConnection(settings.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT id, created_at FROM public.notification_jobs WHERE account_id = $1 ORDER BY id",
            conn);
        cmd.Parameters.AddWithValue(accountId);
        var map = new Dictionary<Guid, DateTimeOffset>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            map[reader.GetGuid(0)] = reader.GetFieldValue<DateTimeOffset>(1);
        }

        return map;
    }

    internal static void WrapAuthority(
        IServiceCollection services,
        Func<IMerchantNoticeRecipientAuthority, IMerchantNoticeRecipientAuthority> wrap)
    {
        var original = services.Last(d => d.ServiceType == typeof(IMerchantNoticeRecipientAuthority));
        services.Remove(original);
        services.AddScoped(provider =>
        {
            var inner = (IMerchantNoticeRecipientAuthority)(original.ImplementationType is { } impl
                ? ActivatorUtilities.CreateInstance(provider, impl)
                : original.ImplementationFactory!(provider));
            return wrap(inner);
        });
    }

    private sealed class ObservationCommitGapBarrier
    {
        private int _armed;
        public TaskCompletionSource EnteredHttp { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseHttp { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ArmNext()
        {
            EnteredHttp = new(TaskCreationOptions.RunContinuationsAsynchronously);
            ReleaseHttp = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref _armed, 1);
        }

        public bool TryConsume() => Interlocked.Exchange(ref _armed, 0) == 1;
    }

    private sealed class BarrierNoticeAuthority(
        IMerchantNoticeRecipientAuthority inner,
        ObservationCommitGapBarrier barrier) : IMerchantNoticeRecipientAuthority
    {
        public bool Enabled => inner.Enabled;

        public async Task<NoticeRecipientAuthorityResponseV1?> InspectAsync(
            NoticeRecipientAuthorityRequestV1 request,
            CancellationToken ct)
        {
            var result = await inner.InspectAsync(request, ct);
            if (barrier.TryConsume())
            {
                barrier.EnteredHttp.TrySetResult();
                await barrier.ReleaseHttp.Task.WaitAsync(ct);
            }

            return result;
        }
    }

    internal sealed class CountingNoticeAuthority(
        IMerchantNoticeRecipientAuthority inner,
        ConcurrentDictionary<Guid, int> counts) : IMerchantNoticeRecipientAuthority
    {
        public bool Enabled => inner.Enabled;

        public Task<NoticeRecipientAuthorityResponseV1?> InspectAsync(
            NoticeRecipientAuthorityRequestV1 request,
            CancellationToken ct)
        {
            counts.AddOrUpdate(request.AccountId, 1, (_, current) => current + 1);
            return inner.InspectAsync(request, ct);
        }
    }
}
