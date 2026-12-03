using System.Collections.Concurrent;
using Intelibill.Licensing.Application.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;
using static Intelibill.Licensing.Integration.Tests.LicenceNoticePlanningTests;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Change-driven reminder planning. Its own class, so it runs beside the other notice planning tests; every test
/// takes its databases from the class fixture.
/// </summary>
public sealed class LicenceNoticeScheduledPlanningTests(LicensingPostgreSqlFixture database)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    private static readonly ScheduledPlanningSettings ScheduledSettings = new(
        MaxAccounts: 100,
        TermPageSize: 50,
        MemberPageSize: 50,
        PreDue: TimeSpan.FromMinutes(10));

    [Fact]
    public async Task ScheduledPlanningCallsMerchantOnlyAfterAChangeOrShortlyBeforeADueTime()
    {
        var callCounts = new ConcurrentDictionary<Guid, int>();
        await using var paid = await SubscriptionRenewalFixture.StartAsync(
            database,
            Utc("2028-03-10T04:30:00Z"),
            services: services => WrapAuthority(services, inner => new CountingNoticeAuthority(inner, callCounts)));
        var package = await paid.PackageAsync(1, ["Scheduled Store"]);
        await PurchaseAsync(package, "Month");
        await RefundRequestTests.DrainAsync(paid);
        callCounts.Clear();
        var services = paid.Hosts.Licensing.Services;

        // The purchase committed, so the account is due once.
        Assert.Equal(1, (await RunScheduledPassAsync(services)).Planned);
        Assert.Equal(10L, await CountJobsForAccountAsync(paid.Hosts.LicensingOwner, package.Account));
        Assert.True(callCounts.ContainsKey(package.Account));

        callCounts.Clear();
        Assert.Equal(0, (await RunScheduledPassAsync(services)).Planned);
        Assert.Empty(callCounts);

        // Shortly before the first reminder falls due the recipients are read once more.
        var firstDue = (DateTime)(await LicensingPostgreSqlFixture.ReadScalarAsync(
            paid.Hosts.LicensingOwner,
            $"SELECT min(due_at) FROM public.notification_jobs WHERE account_id = '{package.Account:D}'"))!;
        paid.At(new DateTimeOffset(firstDue, TimeSpan.Zero).AddMinutes(-5));
        Assert.Equal(1, (await RunScheduledPassAsync(services)).Planned);
        Assert.True(callCounts.ContainsKey(package.Account));

        callCounts.Clear();
        Assert.Equal(0, (await RunScheduledPassAsync(services)).Planned);
        Assert.Empty(callCounts);
    }

    [Fact]
    public async Task ChangeDrivenBackgroundPlanningSchedulesATrialAndThenANewManager()
    {
        var extras = new Dictionary<string, string?>
        {
            ["Notifications:PlanInBackground"] = "true",
            ["Notifications:ChangeDriven"] = "true",
            ["Notifications:IntervalMilliseconds"] = "100",
        };
        await using var delivery = await EntitlementDeliveryFixture.StartAsync(database, licensingExtras: extras);
        var trial = delivery.Trial;
        var owner = await SignInAsync(trial.Hosts, Intelibill.Domain.Enums.ShopRole.Owner);
        var payer = await SignInAsync(trial.Hosts);
        var account = await CreateAccountAsync(payer.Client);
        await EntitlementDeliveryFixture.LinkAsync(account, payer, owner);
        Assert.Equal("Applied", (await ShopTrialTests.StartAndWaitAsync(owner, trial.Accept())).Status);

        var expectedDueAt = ShopTrialFixture.Start.AddDays(11);
        Assert.Equal(1L, await WaitForScheduledCountAsync(trial.LicensingOwner, account, $"user:{payer.UserId:D}", expectedDueAt));

        var manager = await SignInAsync(trial.Hosts);
        await OwnershipTransferTests.InviteManagerAsync(payer.Client, account, manager.Client, manager.Email);
        Assert.Equal(1L, await WaitForScheduledCountAsync(trial.LicensingOwner, account, $"user:{manager.UserId:D}", expectedDueAt));
    }

    [Fact]
    public async Task ASweepRequestsPlanningForLiveAccountsThatHaveNoSchedule()
    {
        await using var paid = await SubscriptionRenewalFixture.StartAsync(database, Utc("2028-03-10T04:30:00Z"));
        var package = await paid.PackageAsync(1, ["Backfilled Store"]);
        await PurchaseAsync(package, "Month");
        await RefundRequestTests.DrainAsync(paid);
        await ExecuteAsPlannerAsync(paid.Hosts.LicensingOwner, "DELETE FROM public.notification_planning_schedule");
        var services = paid.Hosts.Licensing.Services;
        Assert.Equal(0, (await RunScheduledPassAsync(services)).Planned);

        await using (var scope = services.CreateAsyncScope())
        {
            var planning = scope.ServiceProvider.GetRequiredService<ScheduledNotificationPlanning>();
            Assert.Equal(1, await planning.RequestLiveAccountsAsync(CancellationToken.None));
        }

        Assert.Equal(1, (await RunScheduledPassAsync(services)).Planned);
        Assert.Equal(10L, await CountJobsForAccountAsync(paid.Hosts.LicensingOwner, package.Account));
    }

    [Fact]
    public async Task AChangeCommittedWhilePlanningKeepsTheAccountDue()
    {
        await using var paid = await SubscriptionRenewalFixture.StartAsync(database, Utc("2028-03-10T04:30:00Z"));
        var package = await paid.PackageAsync(1, ["Racing Store"]);
        await PurchaseAsync(package, "Month");
        await RefundRequestTests.DrainAsync(paid);
        await using var scope = paid.Hosts.Licensing.Services.CreateAsyncScope();
        var schedule = scope.ServiceProvider.GetRequiredService<INotificationPlanningSchedule>();
        var now = Utc("2028-03-10T04:30:00Z");
        var claimed = Assert.Single(await schedule.ReadDueAsync(now, 10, CancellationToken.None));

        await ExecuteAsPlannerAsync(
            paid.Hosts.LicensingOwner,
            "UPDATE public.notification_planning_schedule SET change_pending = true, revision = revision + 1");
        await schedule.CompleteAsync(claimed, nextPlanAt: null, CancellationToken.None);

        var stillDue = Assert.Single(await schedule.ReadDueAsync(now, 10, CancellationToken.None));
        Assert.Equal(claimed.AccountId, stillDue.AccountId);
        Assert.Equal(claimed.Revision + 1, stillDue.Revision);

        await schedule.CompleteAsync(stillDue, nextPlanAt: now.AddDays(1), CancellationToken.None);
        Assert.Empty(await schedule.ReadDueAsync(now, 10, CancellationToken.None));
        Assert.Single(await schedule.ReadDueAsync(now.AddDays(1), 10, CancellationToken.None));
    }

    [Fact]
    public async Task EntitlementAcknowledgementDoesNotScheduleReminderPlanningWhileRealBillingChangesStillDo()
    {
        var callCounts = new ConcurrentDictionary<Guid, int>();
        await using var paid = await SubscriptionRenewalFixture.StartAsync(
            database,
            Utc("2028-03-10T04:30:00Z"),
            services: services => WrapAuthority(services, inner => new CountingNoticeAuthority(inner, callCounts)));
        var package = await paid.PackageAsync(1, ["Ack Quiet Store"]);
        await PurchaseAsync(package, "Month");
        await RefundRequestTests.DrainAsync(paid);
        var services = paid.Hosts.Licensing.Services;

        Assert.Equal(1, (await RunScheduledPassAsync(services)).Planned);
        callCounts.Clear();
        Assert.Equal(0, (await RunScheduledPassAsync(services)).Planned);
        Assert.Empty(callCounts);

        // Trigger a routine reconciliation and drain both snapshot delivery and merchant acknowledgement.
        var shopId = package.Shops[0].ShopId;
        await LicensingPostgreSqlFixture.ExecuteAsync(paid.Hosts.LicensingOwner, $"""
            UPDATE public.entitlement_shop_heads
            SET next_verification_at = timestamptz '2020-01-01T00:00:00Z'
            WHERE shop_id = '{shopId:D}'
            """);
        await paid.Checkout.Delivery.ScanAsync(source: true);
        await RefundRequestTests.DrainAsync(paid);

        // The acknowledgement updated delivery status without marking the account due for reminder planning.
        Assert.Equal(0, (await RunScheduledPassAsync(services)).Planned);
        Assert.Empty(callCounts);

        // A real billing change still makes the account due for reminder planning.
        var manager = await SignInAsync(paid.Hosts);
        await OwnershipTransferTests.InviteManagerAsync(package.Payer.Client, package.Account, manager.Client, manager.Email);
        Assert.Equal(1, (await RunScheduledPassAsync(services)).Planned);
        Assert.True(callCounts.ContainsKey(package.Account));
    }

    private static async Task<ScheduledPlanningPass> RunScheduledPassAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var planning = scope.ServiceProvider.GetRequiredService<ScheduledNotificationPlanning>();
        return await planning.PlanDueAsync(ScheduledSettings, CancellationToken.None);
    }

    private static async Task ExecuteAsPlannerAsync(NpgsqlConnectionStringBuilder settings, string sql)
    {
        await using var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT set_config('app.notification_planner', 'on', true); " + sql,
            connection,
            transaction);
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }
}
