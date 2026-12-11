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
    [Fact]
    public async Task ConcurrentPlannersRetainOneSemanticIntentPerRecipient()
    {
        var jan31 = Utc("2028-01-31T04:30:00Z");
        await using var paid = await SubscriptionRenewalFixture.StartAsync(
            database,
            jan31,
            settings: new Dictionary<string, string?>(SimulatorPurchaseFixture.SimulatorSettings)
            {
                ["Database:MaxPoolSize"] = "6",
                ["Notifications:PlanInBackground"] = "false",
            });

        var package = await paid.PackageAsync(2, ["Branch One", "Branch Two"]);
        await PurchaseAsync(package, "Month");
        await RefundRequestTests.DrainAsync(paid);
        var staff1 = await SignInAsync(paid.Hosts, ShopRole.Staff, package.Shops[0].ShopId);
        var staff2 = await SignInAsync(paid.Hosts, ShopRole.Staff, package.Shops[1].ShopId);

        var observedPids = await RunTwoPlannerRaceWithRollbackAsync(paid, package);
        Assert.Equal(2, observedPids.Distinct().Count());

        var baselineRows = await ReadAllJobIdsAndCreatedAtAsync(paid.Hosts.LicensingOwner, package.Account);
        Assert.Equal(25, baselineRows.Count);
        Assert.Equal(
            5,
            (await ReadJobsForRecipientAsync(
                paid.Hosts.LicensingOwner,
                package.Account,
                LicenseNoticesV1.ScopeAccount,
                $"user:{package.Payer.UserId:D}")).Count);
        Assert.Equal(
            5,
            (await ReadJobsForRecipientAsync(
                paid.Hosts.LicensingOwner,
                package.Account,
                LicenseNoticesV1.ScopeShop,
                $"user:{staff1.UserId:D}")).Count);
        Assert.Equal(
            5,
            (await ReadJobsForRecipientAsync(
                paid.Hosts.LicensingOwner,
                package.Account,
                LicenseNoticesV1.ScopeShop,
                $"user:{staff2.UserId:D}")).Count);

        await AssertReplayHeartbeatAndFreshScopeInvarianceAsync(paid, package, baselineRows);
    }

    [Fact]
    public async Task RoleRemovalRaceWithEnqueueBlocksRevokedCommercialRecipient()
    {
        var jan31 = Utc("2028-01-31T04:30:00Z");
        await using var paid = await SubscriptionRenewalFixture.StartAsync(
            database,
            jan31,
            settings: new Dictionary<string, string?>(SimulatorPurchaseFixture.SimulatorSettings)
            {
                ["Database:MaxPoolSize"] = "4",
                ["Notifications:PlanInBackground"] = "false",
            });
        var package = await paid.PackageAsync(1, ["Race Store"]);
        await PurchaseAsync(package, "Month");
        await RefundRequestTests.DrainAsync(paid);

        await using var gate = new NpgsqlConnection(paid.Hosts.LicensingOwner.ConnectionString);
        await gate.OpenAsync();
        await using var monitor = new NpgsqlConnection(paid.Hosts.LicensingOwner.ConnectionString);
        await monitor.OpenAsync();

        // Control: hold FOR NO KEY UPDATE, observe planner FOR SHARE wait, rollback -> scheduled.
        var controlManager = await SignInAsync(paid.Hosts);
        var controlMembership = await InviteBillingManagerAsync(
            paid.Hosts.LicensingOwner,
            package.Payer.Client,
            package.Account,
            controlManager);
        await using (var barrier = await gate.BeginTransactionAsync())
        {
            await HoldMemberRowAsync(barrier, controlMembership);
            var planTask = RunPlannerPassAsync(paid.Hosts.Licensing.Services);
            await WaitForMemberShareLockAsync(monitor, planTask);
            await barrier.RollbackAsync();
            Assert.True((await planTask).Inserted >= 5);
        }

        Assert.Equal(
            5,
            (await ReadJobsForRecipientAsync(
                paid.Hosts.LicensingOwner,
                package.Account,
                LicenseNoticesV1.ScopeAccount,
                $"user:{controlManager.UserId:D}")).Count);

        // Race: hold FOR NO KEY UPDATE, observe FOR SHARE wait, commit removal -> 0 rows.
        var revokedManager = await SignInAsync(paid.Hosts);
        var revokedMembership = await InviteBillingManagerAsync(
            paid.Hosts.LicensingOwner,
            package.Payer.Client,
            package.Account,
            revokedManager);
        await using (var barrier = await gate.BeginTransactionAsync())
        {
            await HoldMemberRowAsync(barrier, revokedMembership);
            var planTask = RunPlannerPassAsync(paid.Hosts.Licensing.Services);
            await WaitForMemberShareLockAsync(monitor, planTask);
            await CommitMemberRemovalAsync(gate, barrier, revokedMembership);
            Assert.True((await planTask).SkippedAuthorityChanged >= 5);
        }

        Assert.Empty(
            await ReadJobsForRecipientAsync(
                paid.Hosts.LicensingOwner,
                package.Account,
                LicenseNoticesV1.ScopeAccount,
                $"user:{revokedManager.UserId:D}"));
    }

    [Fact]
    public async Task CommitPreconditionsRejectStaleDeadlineOrAffiliationChangedDuringHttpGap()
    {
        var trialStart = Utc("2028-02-01T04:30:00Z");
        var trialClock = new BillingDelegationClock { Now = trialStart };
        var gap = new ObservationCommitGapBarrier();
        await using var delivery = await EntitlementDeliveryFixture.StartAsync(
            database,
            businessClock: trialClock,
            licensingServices: services => WrapAuthority(services, inner => new BarrierNoticeAuthority(inner, gap)));
        var trial = delivery.Trial;
        var shopOwner = await SignInAsync(trial.Hosts, ShopRole.Owner);
        var payer = await SignInAsync(trial.Hosts);
        var account = await CreateAccountAsync(payer.Client);
        await EntitlementDeliveryFixture.LinkAsync(account, payer, shopOwner);
        Assert.Equal("Applied", (await ShopTrialTests.StartAndWaitAsync(shopOwner, trial.Accept())).Status);

        // Start planner; pause during merchant HTTP lookup (between ReadAccountPlanContextAsync and CommitPlannedJobsAsync).
        gap.ArmNext();
        var stalePass = RunPlannerPassAsync(trial.Hosts.Licensing.Services);
        await gap.EnteredHttp.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // Commit a trial extension on an independent connection during the HTTP gap (moves deadline Feb 15 -> Feb 25).
        await ExtendTrialAsync(trial.CatalogueManager!, account, shopOwner.ShopId, Utc("2028-02-25T04:30:00Z"));
        gap.ReleaseHttp.TrySetResult();

        var staleResult = await stalePass;
        Assert.Equal(0, staleResult.Inserted);
        Assert.True(staleResult.SkippedAuthorityChanged >= 4);
        Assert.Equal(0L, await CountJobsForAccountAsync(trial.LicensingOwner, account));

        // Subsequent pass observes the extended deadline and inserts ONLY the new Feb 22 / Feb 24 keys.
        var freshResult = await RunPlannerPassAsync(trial.Hosts.Licensing.Services);
        Assert.True(freshResult.Inserted >= 4);
        Assert.Equal(
            [
                (LicenseNoticesV1.ThresholdTrialMinus3Days, Utc("2028-02-22T04:30:00Z")),
                (LicenseNoticesV1.ThresholdTrialMinus1Day, Utc("2028-02-24T04:30:00Z")),
            ],
            await ReadScheduledThresholdsAsync(trial.LicensingOwner, account, LicenseNoticesV1.ScopeAccount, $"user:{payer.UserId:D}"));
    }

    [Fact]
    public async Task BoundedDiscoverySkipsExpiredOnlyAccountsWithoutMerchantTrafficAndPagesCandidates()
    {
        var jan31 = Utc("2028-01-31T04:30:00Z");
        var callCounts = new ConcurrentDictionary<Guid, int>();
        await using var paid = await SubscriptionRenewalFixture.StartAsync(
            database,
            jan31,
            services: services => WrapAuthority(services, inner => new CountingNoticeAuthority(inner, callCounts)));

        // Expired-only account (paid term ending Feb 29, grace ending Mar 7 -> expired by Mar 10).
        var expiredPkg = await paid.PackageAsync(1, ["Expired Store"]);
        await PurchaseAsync(expiredPkg, "Month");
        await RefundRequestTests.DrainAsync(paid);

        // Two active accounts starting Mar 10 so multiple discovery pages exist.
        paid.At(Utc("2028-03-10T04:30:00Z"));
        var activeA = await paid.PackageAsync(1, ["Active Store A"]);
        await PurchaseAsync(activeA, "Month");
        var activeB = await paid.PackageAsync(1, ["Active Store B"]);
        await PurchaseAsync(activeB, "Month");
        await RefundRequestTests.DrainAsync(paid);

        callCounts.Clear();
        await using var scope = paid.Hosts.Licensing.Services.CreateAsyncScope();
        var planner = scope.ServiceProvider.GetRequiredService<NotificationPlanner>();

        // Tick 1: maxAccounts=1 handles first eligible account; Tick 2 progresses via cursor to second eligible account.
        var tick1 = await planner.PlanBatchAsync(
            null,
            maxAccounts: 1,
            accountPageSize: 1,
            termPageSize: 50,
            memberPageSize: 50,
            CancellationToken.None);
        Assert.Equal(1, tick1.Pass.AccountsScanned);
        Assert.NotNull(tick1.NextAfterAccount);

        var tick2 = await planner.PlanBatchAsync(
            tick1.NextAfterAccount,
            maxAccounts: 1,
            accountPageSize: 1,
            termPageSize: 50,
            memberPageSize: 50,
            CancellationToken.None);
        Assert.Equal(1, tick2.Pass.AccountsScanned);

        // Zero merchant recipient HTTP calls were ever issued for the expired-only account!
        Assert.False(callCounts.ContainsKey(expiredPkg.Account));
        Assert.Equal(0L, await CountJobsForAccountAsync(paid.Hosts.LicensingOwner, expiredPkg.Account));
        Assert.Equal(10L, await CountJobsForAccountAsync(paid.Hosts.LicensingOwner, activeA.Account));
        Assert.Equal(10L, await CountJobsForAccountAsync(paid.Hosts.LicensingOwner, activeB.Account));

        // Newly added billing manager on activeA is discovered on wrap-around without duplicating existing rows.
        var newManager = await SignInAsync(paid.Hosts);
        await InviteBillingManagerAsync(paid.Hosts.LicensingOwner, activeA.Payer.Client, activeA.Account, newManager);
        var concurrent = await Task.WhenAll(
            RunPlannerPassAsync(paid.Hosts.Licensing.Services, accountPageSize: 1),
            RunPlannerPassAsync(paid.Hosts.Licensing.Services, accountPageSize: 1));
        Assert.Equal(5, concurrent[0].Inserted + concurrent[1].Inserted);
        Assert.Equal(15L, await CountJobsForAccountAsync(paid.Hosts.LicensingOwner, activeA.Account));
        Assert.False(callCounts.ContainsKey(expiredPkg.Account));
    }
}
