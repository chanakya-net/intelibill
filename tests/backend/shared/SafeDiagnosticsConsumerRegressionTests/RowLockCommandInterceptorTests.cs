using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Intelibill.SafeDiagnosticsConsumerRegressionTests;

public sealed class RowLockCommandInterceptorTests
{
    private static RowLockCommandInterceptor CreateSut() => RowLockCommandInterceptor.Instance;

    [Theory]
    [InlineData("for-update")]
    [InlineData("for-share")]
    [InlineData("for-no-key-update")]
    [InlineData("for-update-skip-locked")]
    public async Task TaggedSelect_RefusesWithoutTransaction_InSyncAndAsyncPaths(string mode)
    {
        var sut = CreateSut();
        await using var db = CreateDb();
        await using var command = new NpgsqlCommand($"-- intelibill:lock:{mode}\n\nSELECT 1;");
        var eventData = Event(db, command);

        Assert.Throws<InvalidOperationException>(() => sut.ReaderExecuting(command, eventData, default));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await sut.ReaderExecutingAsync(command, eventData, default));
        Assert.Throws<InvalidOperationException>(() => sut.ScalarExecuting(command, eventData, default));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await sut.ScalarExecutingAsync(command, eventData, default));
    }

    [Fact]
    public async Task UntaggedCommand_IsNotChanged()
    {
        var sut = CreateSut();
        await using var db = CreateDb();
        const string sql = "-- ordinary query tag\nSELECT 1;";
        await using var command = new NpgsqlCommand(sql);
        var eventData = Event(db, command);

        sut.ReaderExecuting(command, eventData, default);
        await sut.ReaderExecutingAsync(command, eventData, default);

        Assert.Equal(sql, command.CommandText);
    }

    [Fact]
    public void TagTextInsideSqlLiteral_IsNotTreatedAsLockTag()
    {
        var sut = CreateSut();
        using var db = CreateDb();
        const string sql = "SELECT '-- intelibill:lock:for-update'";
        using var command = new NpgsqlCommand(sql);

        sut.ReaderExecuting(command, Event(db, command), default);

        Assert.Equal(sql, command.CommandText);
    }

    [Theory]
    [InlineData("SET LOCAL statement_timeout = '1s';\n-- intelibill:lock:for-update\nSELECT 1")]
    [InlineData("SELECT set_config('app.scope', 'value', true);\n-- intelibill:lock:for-share\nSELECT 1")]
    public async Task SqlBeforeTheLockTagFailsInsteadOfSilentlyDroppingTheLock(string sql)
    {
        var sut = CreateSut();
        await using var db = CreateDb();
        await using var command = new NpgsqlCommand(sql);
        var eventData = Event(db, command);

        var sync = Assert.Throws<InvalidOperationException>(() => sut.ReaderExecuting(command, eventData, default));
        var asyncError = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await sut.ReaderExecutingAsync(command, eventData, default));

        Assert.Contains("must precede all SQL", sync.Message, StringComparison.Ordinal);
        Assert.Equal(sync.Message, asyncError.Message);
        Assert.Equal(sql, command.CommandText);
    }

    [Theory]
    [InlineData("SELECT 'text\n-- intelibill:lock:for-update\nmore text'")]
    [InlineData("SELECT E'text\\\'quoted\n-- intelibill:lock:for-update\nmore text'")]
    [InlineData("SELECT $$text\n-- intelibill:lock:for-update\nmore text$$")]
    [InlineData("SELECT $body$text\n-- intelibill:lock:for-update\nmore text$body$")]
    [InlineData("/* outer /* nested */\n-- intelibill:lock:for-update\n*/ SELECT 1")]
    public void ReservedTagTextInsideQuotedValuesOrBlockCommentsDoesNotRequestALock(string sql)
    {
        var sut = CreateSut();
        using var db = CreateDb();
        using var command = new NpgsqlCommand(sql);

        sut.ReaderExecuting(command, Event(db, command), default);

        Assert.Equal(sql, command.CommandText);
    }

    [Fact]
    public void ConflictingModes_AreRejected()
    {
        var sut = CreateSut();
        using var db = CreateDb();
        using var command = new NpgsqlCommand("-- intelibill:lock:for-update\n-- intelibill:lock:for-share\nSELECT 1");

        Assert.Throws<InvalidOperationException>(() => sut.ReaderExecuting(command, Event(db, command), default));
    }

    [Theory]
    [InlineData("UPDATE persistence_rows SET value = value")]
    [InlineData("DELETE FROM persistence_rows")]
    public async Task TaggedNonSelect_IsRejected(string sql)
    {
        var sut = CreateSut();
        await using var db = CreateDb();
        await using var command = new NpgsqlCommand($"-- intelibill:lock:for-update\n{sql}");
        var eventData = Event(db, command);

        Assert.Throws<InvalidOperationException>(() => sut.NonQueryExecuting(command, eventData, default));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await sut.NonQueryExecutingAsync(command, eventData, default));
    }

    [Theory]
    [InlineData("for-update")]
    [InlineData("for-share")]
    [InlineData("for-no-key-update")]
    [InlineData("for-update-skip-locked")]
    public void Extensions_PreserveEntityProjectionIncludingXmin(string mode)
    {
        using var db = CreateDb();
        var query = mode switch
        {
            "for-update" => db.Rows.ForUpdate(),
            "for-share" => db.Rows.ForShare(),
            "for-no-key-update" => db.Rows.ForNoKeyUpdate(),
            _ => db.Rows.ForUpdateSkipLocked(),
        };

        var sql = query.Where(row => row.Id == 1).Take(1).ToQueryString();

        Assert.Contains($"-- intelibill:lock:{mode}", sql, StringComparison.Ordinal);
        Assert.Contains("xmin", sql, StringComparison.Ordinal);
        Assert.Contains("LIMIT", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TransactionLocalPrimitives_RefuseWithoutTransaction()
    {
        await using var db = CreateDb();

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SetLocalConfigAsync("app.tenant", "value", CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SetLocalConfigsAsync([], CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.AcquireAdvisoryXactLockAsync(1, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.AcquireHashedAdvisoryXactLockAsync("key", CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.EnterLockBudgetAsync(LockWait.Brief, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Rows.ForUpdate().LockListAsync(db, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Rows.ForUpdate().LockSingleOrDefaultAsync(db, CancellationToken.None));
    }

    private static PersistenceTestDb CreateDb() => new("Host=localhost;Database=unused;Username=unused", CreateSut());

    private static CommandEventData Event(DbContext db, NpgsqlCommand command) => new(
        new EventDefinition(
            db.GetService<ILoggingOptions>(),
            RelationalEventId.CommandExecuting,
            LogLevel.Debug,
            "CommandExecuting",
            _ => (_, _) => { }),
        (_, _) => "",
        db.Database.GetDbConnection(),
        command,
        command.CommandText,
        db,
        DbCommandMethod.ExecuteReader,
        Guid.NewGuid(),
        Guid.NewGuid(),
        false,
        false,
        DateTimeOffset.UtcNow,
        CommandSource.LinqQuery);
}
