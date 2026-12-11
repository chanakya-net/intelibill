using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Options;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class LicensingPreparedStatementsTests(LicensingPostgreSqlFixture database)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public void LicensingDatabaseOptions_DefaultsAndValidatesMaxAutoPrepare()
    {
        var defaults = CreateValidOptions();
        var defaultConn = new NpgsqlConnectionStringBuilder(defaults.ToConnectionString());

        Assert.True(defaults.IsValid());
        Assert.Equal(LicensingDatabaseOptions.DefaultMaxAutoPrepare, defaultConn.MaxAutoPrepare);

        var disabled = CreateValidOptions(maxAutoPrepare: 0);
        Assert.True(disabled.IsValid());
        Assert.Equal(0, new NpgsqlConnectionStringBuilder(disabled.ToConnectionString()).MaxAutoPrepare);

        var custom = CreateValidOptions(maxAutoPrepare: 128);
        Assert.True(custom.IsValid());
        Assert.Equal(128, new NpgsqlConnectionStringBuilder(custom.ToConnectionString()).MaxAutoPrepare);

        Assert.False(CreateValidOptions(maxAutoPrepare: -1).IsValid());
        Assert.False(CreateValidOptions(maxAutoPrepare: 501).IsValid());
    }

    [Fact]
    public async Task MaxAutoPrepare_WorksWithLicensingRlsBillingChangesAndListen()
    {
        await using var fixture = await BillingDelegationFixture.CreateAsync(database);
        var connectionString = new NpgsqlConnectionStringBuilder(fixture.Runtime.ConnectionString)
        {
            Pooling = true,
            MaxPoolSize = 1,
            MaxAutoPrepare = LicensingDatabaseOptions.DefaultMaxAutoPrepare,
        }.ConnectionString;

        await using var dataSource = new NpgsqlDataSourceBuilder(connectionString).Build();
        var (accountA, actorA, accountB, actorB) = await SeedTwoBillingAccountsAsync(dataSource);

        for (var i = 0; i < 12; i++)
        {
            var account = i % 2 == 0 ? accountA : accountB;
            var actor = i % 2 == 0 ? actorA : actorB;
            await AssertIsolatedAccountTransactionAsync(dataSource, account, actor, flushBillingChanges: true);
        }

        await AssertNoLeakedContextAndStatementsPreparedAsync(dataSource);
        await RunListenCycleAsync(dataSource);
        await AssertIsolatedAccountTransactionAsync(dataSource, accountA, actorA, flushBillingChanges: false);
    }

    private static async Task<(Guid AccountA, Guid ActorA, Guid AccountB, Guid ActorB)>
        SeedTwoBillingAccountsAsync(NpgsqlDataSource dataSource)
    {
        var now = DateTimeOffset.UtcNow;
        var hashA = Enumerable.Repeat((byte)1, 32).ToArray();
        var hashB = Enumerable.Repeat((byte)2, 32).ToArray();
        var (accountA, actorA) = await SeedBillingAccountAsync(dataSource, "Account A", hashA, now);
        var (accountB, actorB) = await SeedBillingAccountAsync(dataSource, "Account B", hashB, now);
        return (accountA, actorA, accountB, actorB);
    }

    private static async Task<(Guid AccountId, Guid ActorId)> SeedBillingAccountAsync(
        NpgsqlDataSource dataSource,
        string name,
        byte[] hash,
        DateTimeOffset now)
    {
        var accountId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var (account, owner) = BillingAccount.Create(accountId, name, actorId, Guid.NewGuid(), hash, now);

        await using var db = CreateLicensingContext(dataSource);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.SetLocalConfigsAsync(
        [
            ("app.billing_account_id", accountId.ToString()),
            ("app.billing_actor_id", actorId.ToString()),
        ], CancellationToken.None);
        var created = await new BillingAccountStore(db).TryCreateAsync(account, owner, CancellationToken.None);
        Assert.True(created);
        await tx.CommitAsync();
        return (accountId, actorId);
    }

    private static async Task AssertIsolatedAccountTransactionAsync(
        NpgsqlDataSource dataSource,
        Guid expectedAccountId,
        Guid actorId,
        bool flushBillingChanges)
    {
        await using var db = CreateLicensingContext(dataSource);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.SetLocalConfigsAsync(
        [
            ("app.billing_account_id", expectedAccountId.ToString()),
            ("app.billing_actor_id", actorId.ToString()),
        ], CancellationToken.None);

        var accounts = await db.Set<BillingAccount>().AsNoTracking().ToListAsync();
        var visible = Assert.Single(accounts);
        Assert.Equal(expectedAccountId, visible.Id);

        if (flushBillingChanges)
        {
            await BillingChangeVersions.AccountAsync(db, expectedAccountId, CancellationToken.None);
            await BillingChangeVersions.ActorAsync(db, actorId, CancellationToken.None);
        }

        await tx.CommitAsync();
    }

    private static async Task AssertNoLeakedContextAndStatementsPreparedAsync(NpgsqlDataSource dataSource)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var leakCheck = new NpgsqlCommand(
            "SELECT coalesce(current_setting('app.billing_account_id', true), '') " +
            "|| coalesce(current_setting('app.billing_actor_id', true), '')",
            connection);
        Assert.Equal(string.Empty, (string?)await leakCheck.ExecuteScalarAsync());

        await using var preparedCmd = new NpgsqlCommand("SELECT count(*)::int FROM pg_prepared_statements", connection);
        var preparedCount = (int)(await preparedCmd.ExecuteScalarAsync())!;
        Assert.True(preparedCount >= 3);
    }

    private static async Task RunListenCycleAsync(NpgsqlDataSource dataSource)
    {
        await using var listenConn = await dataSource.OpenConnectionAsync();
        await using var listen = new NpgsqlCommand($"LISTEN {BillingChangeHintV1.Channel}", listenConn);
        await listen.ExecuteNonQueryAsync();
        await using var probe = new NpgsqlCommand("SELECT 1", listenConn);
        await probe.ExecuteNonQueryAsync();
    }

    private static LicensingDatabaseOptions CreateValidOptions(int maxAutoPrepare = LicensingDatabaseOptions.DefaultMaxAutoPrepare) => new()
    {
        Host = "localhost",
        Database = "intelibill_licensing_dev",
        Username = "intelibill_licensing_app",
        Password = "secret",
        MaxAutoPrepare = maxAutoPrepare,
    };

    private static LicensingDbContext CreateLicensingContext(NpgsqlDataSource dataSource)
    {
        var options = new DbContextOptionsBuilder<LicensingDbContext>()
            .UseNpgsql(dataSource)
            .UseSnakeCaseNamingConvention()
            .Options;
        return new LicensingDbContext(options);
    }
}
