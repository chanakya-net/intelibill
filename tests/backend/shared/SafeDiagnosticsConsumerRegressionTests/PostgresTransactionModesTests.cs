using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.SafeDiagnosticsConsumerRegressionTests;

public sealed class PostgresTransactionModesTests(PostgresPersistenceFixture database)
    : IClassFixture<PostgresPersistenceFixture>
{
    [Fact]
    public async Task ReadOnlyModeAppliesToTheExistingTransaction()
    {
        await using var db = CreateSut();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.SetReadOnlyAsync(CancellationToken.None);

        var readOnly = await db.Database.SqlQuery<bool>($"SELECT current_setting('transaction_read_only') = 'on' AS \"Value\"")
            .SingleAsync();
        Assert.True(readOnly);
        var failure = await Assert.ThrowsAsync<PostgresException>(() => db.Rows
            .Where(row => row.Id == 1).ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Value, "refused")));
        Assert.Equal("25006", failure.SqlState);
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task DeferredConstraintsAreCheckedBeforeTheCallerCanPublish()
    {
        await using var db = CreateSut();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TEMP TABLE deferred_parent (id integer PRIMARY KEY);
            CREATE TEMP TABLE deferred_child (parent_id integer REFERENCES deferred_parent(id) DEFERRABLE INITIALLY DEFERRED);
            INSERT INTO deferred_child(parent_id) VALUES (42);
            """);

        var failure = await Assert.ThrowsAsync<PostgresException>(() => db.CheckDeferredConstraintsAsync(CancellationToken.None));
        Assert.Equal("23503", failure.SqlState);
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task TimestampSettingKeepsPostgreSqlTextFormattingAndIsTransactionLocal()
    {
        await using var db = CreateSut();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var timestamp = new DateTimeOffset(2026, 12, 11, 10, 20, 30, TimeSpan.Zero).AddTicks(1_234_560);
        await db.SetLocalConfigAsync("app.evaluated_at", timestamp, CancellationToken.None);

        var exact = await db.Database.SqlQuery<bool>(
            $"SELECT current_setting('app.evaluated_at') = {timestamp}::text AS \"Value\"").SingleAsync();
        Assert.True(exact);
        await transaction.RollbackAsync();
        var cleared = await db.Database.SqlQuery<string?>(
            $"SELECT nullif(current_setting('app.evaluated_at', true), '') AS \"Value\"").SingleAsync();
        Assert.Null(cleared);
    }

    [Fact]
    public async Task TransactionModesRefuseAnAbsentTransaction()
    {
        await using var db = CreateSut();
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SetReadOnlyAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.CheckDeferredConstraintsAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SetLocalConfigAsync(
            "app.evaluated_at", DateTimeOffset.UtcNow, CancellationToken.None));
    }

    private PersistenceTestDb CreateSut() => new(database.ConnectionString);
}
