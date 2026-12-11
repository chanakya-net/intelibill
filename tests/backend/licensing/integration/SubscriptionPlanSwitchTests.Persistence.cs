using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class SubscriptionPlanSwitchTests
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task SwitchMigrationRollsBackWhileExistingPaidEvidenceSurvives()
#pragma warning restore CA1506
    {
        await using var fixture = await StartAsync(database, April1);
        var (package, prior) = await BuySingleAndPublishUpgradeAsync(fixture);
        var migrated = database.Login(fixture.Hosts.LicensingOwner.Database!, LicensingPostgreSqlFixture.MigratorRole);
        var options = new DbContextOptionsBuilder<LicensingDbContext>()
            .UseNpgsql(migrated.ConnectionString).UseSnakeCaseNamingConvention().Options;
        await using var context = new LicensingDbContext(options);
        var migrator = context.GetService<IMigrator>();
        const string previous = "20261205120000_RemoveTransitionSubscriptionBasis";
        const string current = "20261206100000_PaidPlanSwitches";
        await migrator.MigrateAsync(previous);
        Assert.Equal(DBNull.Value, await fixture.ScalarAsync("SELECT to_regclass('public.plan_switch_credit_allocations')::text"));
        Assert.Equal(April1.AddMonths(1).UtcDateTime, await fixture.ScalarAsync(
            $"SELECT public.term_effective_paid_through('{package.Account:D}', '{prior:D}')"));
        await migrator.MigrateAsync(current);
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner,
            "GRANT SELECT, INSERT ON public.plan_switch_credit_allocations TO licensing_runtime");

        fixture.At(April11.AddMilliseconds(500));
        var quote = await AcceptAsync(package, await RenewalQuoteAsync(package, prior, "Month"));
        var paid = await PayAsync(package, quote);
        SimulatorPurchaseFixture.AssertStatus(paid, "Verified", "Fulfilled", "Applying");
        var cutoff = April11.AddSeconds(1);
        Assert.Equal(cutoff, paid.GetProperty("termStartsAt").GetDateTimeOffset());
        var before = await ShopTermAsync(package, package.Payer);
        Assert.Equal(prior, before.GetProperty("termId").GetGuid());
        Assert.Equal(cutoff, before.GetProperty("accessEndsAt").GetDateTimeOffset());
        var delivery = fixture.Checkout.Delivery;
        var oldSnapshot = (await delivery.LatestSnapshotAsync(package.Payer.ShopId)).Shop;
        Assert.NotNull(oldSnapshot);
        Assert.Equal(prior, oldSnapshot.TermId);
        Assert.Equal(cutoff, oldSnapshot.NextBoundary);
        Assert.Equal(cutoff, oldSnapshot.AccessEndsAt);
        await DrainAsync(fixture);
        SimulatorPurchaseFixture.AssertStatus(await SimulatorPurchaseFixture.StatusAsync(package.Payer.Client, quote),
            "Verified", "Fulfilled", "Applying");
        fixture.At(cutoff);
        var successor = paid.GetProperty("termId").GetGuid();
        Assert.Equal(successor, (await ShopTermAsync(package, package.Payer)).GetProperty("termId").GetGuid());
        await delivery.ScanAsync(source: true);
        var newSnapshot = (await delivery.LatestSnapshotAsync(package.Payer.ShopId)).Shop;
        Assert.NotNull(newSnapshot);
        Assert.Equal(successor, newSnapshot.TermId);
        Assert.Equal(10, newSnapshot.ShopCapacity);
        Assert.Equal(cutoff.AddMonths(1).AddDays(7), newSnapshot.AccessEndsAt);
        await DrainAsync(fixture);
        SimulatorPurchaseFixture.AssertStatus(await SimulatorPurchaseFixture.StatusAsync(package.Payer.Client, quote),
            "Verified", "Fulfilled", "Applied");
        var rollback = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous));
        Assert.Equal(PostgresErrorCodes.CheckViolation, rollback.SqlState);
        Assert.Contains(current, await context.Database.GetAppliedMigrationsAsync());
        Assert.Equal(1L, await fixture.CountAsync("plan_switch_credit_allocations"));
    }

    private static async Task AssertCreditsAreAccountScopedAsync(SubscriptionRenewalFixture fixture, Guid account)
    {
        var runtime = fixture.Hosts.Database.Login(fixture.Hosts.LicensingOwner.Database!, LicensingPostgreSqlFixture.RuntimeRole);
        await using var connection = new NpgsqlConnection(runtime.ConnectionString);
        await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await using var read = new NpgsqlCommand("SELECT count(*) FROM public.plan_switch_credit_allocations", connection);
        Assert.Equal(0L, await read.ExecuteScalarAsync());
        await using var scope = new NpgsqlCommand("SELECT set_config('app.billing_account_id', $1, true)", connection);
        scope.Parameters.AddWithValue(Guid.NewGuid().ToString("D"));
        await scope.ExecuteNonQueryAsync();
        Assert.Equal(0L, await read.ExecuteScalarAsync());
        scope.Parameters[0].Value = account.ToString("D");
        await scope.ExecuteNonQueryAsync();
        Assert.Equal(1L, await read.ExecuteScalarAsync());
        await tx.CommitAsync();
        foreach (var statement in new[] { "UPDATE public.plan_switch_credit_allocations SET amount_paise=1",
            "DELETE FROM public.plan_switch_credit_allocations", "TRUNCATE public.plan_switch_credit_allocations" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() =>
                LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, statement));
            Assert.Equal(PostgresErrorCodes.ObjectNotInPrerequisiteState, refused.SqlState);
        }
    }
}
