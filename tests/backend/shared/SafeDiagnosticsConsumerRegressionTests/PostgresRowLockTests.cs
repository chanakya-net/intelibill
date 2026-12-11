using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.SafeDiagnosticsConsumerRegressionTests;

public sealed class PostgresRowLockTests(PostgresPersistenceFixture database) : IClassFixture<PostgresPersistenceFixture>
{
    private PersistenceTestDb CreateSut(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(database.ConnectionString, [RowLockCommandInterceptor.Instance, .. interceptors]);

    [Theory]
    [InlineData("FOR UPDATE")]
    [InlineData("FOR SHARE")]
    [InlineData("FOR NO KEY UPDATE")]
    [InlineData("FOR UPDATE SKIP LOCKED")]
    public async Task EntityQuery_AppendsLockAfterLimitAndProjectsXmin(string clause)
    {
        var capture = new PersistenceCommandCapture();
        await using var db = CreateSut(capture);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var query = clause switch
        {
            "FOR UPDATE" => db.Rows.ForUpdate(),
            "FOR SHARE" => db.Rows.ForShare(),
            "FOR NO KEY UPDATE" => db.Rows.ForNoKeyUpdate(),
            _ => db.Rows.ForUpdateSkipLocked(),
        };

        var row = await query.OrderBy(row => row.Id).FirstOrDefaultAsync();

        Assert.NotNull(row);
        Assert.NotEqual(0u, row.Version);
        var sql = Assert.Single(capture.Commands);
        Assert.EndsWith(clause, sql, StringComparison.Ordinal);
        Assert.Contains("xmin", sql, StringComparison.Ordinal);
        Assert.True(sql.IndexOf("LIMIT", StringComparison.Ordinal) < sql.LastIndexOf(clause, StringComparison.Ordinal));
    }

    [Fact]
    public void SynchronousQuery_AcquiresRowLock()
    {
        using var db = CreateSut();
        using var transaction = db.Database.BeginTransaction();

        var row = db.Rows.ForUpdate().Single(row => row.Id == 1);

        Assert.Equal(1, row.Id);
        Assert.NotEqual(0u, row.Version);
    }

    [Fact]
    public async Task TaggedQuery_RefusesAutocommit()
    {
        await using var db = CreateSut();

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Rows.ForUpdate().ToListAsync());
        Assert.Throws<InvalidOperationException>(() => db.Rows.ForShare().ToList());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LockHelper_ReloadsPreviouslyTrackedEntity(bool list)
    {
        await using var db = CreateSut();
        var stale = await db.Rows.SingleAsync(row => row.Id == 1);
        var freshValue = Guid.NewGuid().ToString();
        await using (var writer = CreateSut())
        {
            await writer.Rows.Where(row => row.Id == 1).ExecuteUpdateAsync(update => update.SetProperty(row => row.Value, freshValue));
        }

        var staleVersion = stale.Version;
        stale.Value = "unsaved stale value";
        await using var transaction = await db.Database.BeginTransactionAsync();
        var query = db.Rows.Where(row => row.Id == 1).ForUpdate();

        var locked = list
            ? Assert.Single(await query.LockListAsync(db, CancellationToken.None))
            : await query.LockSingleOrDefaultAsync(db, CancellationToken.None);

        Assert.NotNull(locked);
        Assert.Same(stale, locked);
        Assert.Equal(freshValue, locked.Value);
        Assert.NotEqual(staleVersion, locked.Version);
        Assert.Equal(EntityState.Unchanged, db.Entry(locked).State);
    }

    [Fact]
    public async Task LockHelper_TracksNewRowsAndReturnsNullForMissingRow()
    {
        await using var db = CreateSut();
        await using var transaction = await db.Database.BeginTransactionAsync();

        var rows = await db.Rows.OrderBy(row => row.Id).AsNoTracking().ForUpdate().LockListAsync(db, CancellationToken.None);
        var missing = await db.Rows.Where(row => row.Id == -1).ForUpdate().LockSingleOrDefaultAsync(db, CancellationToken.None);

        Assert.Equal(3, rows.Count);
        Assert.All(rows, row => Assert.Equal(EntityState.Unchanged, db.Entry(row).State));
        Assert.Null(missing);
    }

    [Fact]
    public async Task Reinterception_DoesNotAppendDuplicateLockClause()
    {
        var capture = new PersistenceCommandCapture();
        await using var db = CreateSut(new RowLockCommandInterceptor(), capture);
        await using var transaction = await db.Database.BeginTransactionAsync();

        _ = await db.Rows.TagWith("upstream query tag").Where(row => row.Id == 1).ForUpdate().SingleAsync();

        var sql = Assert.Single(capture.Commands);
        Assert.Equal(1, sql.Split("FOR UPDATE", StringSplitOptions.None).Length - 1);
        Assert.EndsWith("FOR UPDATE", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SingleLockHelper_RejectsMultipleRowsBeforeReloadingTrackedInstances()
    {
        var capture = new PersistenceCommandCapture();
        await using var db = CreateSut(capture);
        var tracked = await db.Rows.SingleAsync(row => row.Id == 1);
        tracked.Value = "unsaved";
        capture.Commands.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Rows.ForUpdate().LockSingleOrDefaultAsync(db, CancellationToken.None));

        Assert.Equal("unsaved", tracked.Value);
        Assert.Single(capture.Commands);
    }

    [Fact]
    public async Task SkipLocked_DoesNotReturnContendedRow()
    {
        await using var first = CreateSut();
        await using var second = CreateSut();
        await using var firstTransaction = await first.Database.BeginTransactionAsync();
        await using var secondTransaction = await second.Database.BeginTransactionAsync();
        _ = await first.Rows.Where(row => row.Id == 1).ForUpdate().SingleAsync();

        var available = await second.Rows.OrderBy(row => row.Id).ForUpdateSkipLocked().ToListAsync();

        Assert.Equal([2, 3], available.Select(row => row.Id));
    }

    [Theory]
    [InlineData("Any")]
    [InlineData("Count")]
    [InlineData("Join")]
    [InlineData("SelectMany")]
    [InlineData("Distinct")]
    [InlineData("GroupBy")]
    [InlineData("Include")]
    [InlineData("NestedTag")]
    public async Task UnsafeLockQueryShapesAreRejectedBeforeSendingSql(string shape)
    {
        var capture = new PersistenceCommandCapture();
        await using var db = CreateSut(capture);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var query = db.Rows.ForUpdate();
        Func<Task> execute = shape switch
        {
            "Any" => () => query.AnyAsync(),
            "Count" => () => query.CountAsync(),
            "Join" => () => query.Join(db.Rows, row => row.Id, row => row.Id, (row, other) => row).ToListAsync(),
            "SelectMany" => () => query.SelectMany(row => db.Rows).ToListAsync(),
            "Distinct" => () => query.Distinct().ToListAsync(),
            "GroupBy" => () => query.GroupBy(row => row.Value).Select(group => group.Count()).ToListAsync(),
            "Include" => () => query.Include("Unmapped").ToListAsync(),
            _ => () => db.Rows.Where(row => db.Rows.ForShare().Any(other => other.Id == row.Id)).ToListAsync(),
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(execute);

        Assert.Contains("Row-lock tags", error.Message, StringComparison.Ordinal);
        Assert.Empty(capture.Commands);
    }

    [Fact]
    public async Task ForShare_AllowsAnotherReaderButBlocksAnUpdater()
    {
        await using var first = CreateSut();
        await using var second = CreateSut();
        await using var firstTransaction = await first.Database.BeginTransactionAsync();
        await using var secondTransaction = await second.Database.BeginTransactionAsync();
        await second.SetLocalConfigAsync("lock_timeout", "100ms", CancellationToken.None);
        _ = await first.Rows.Where(row => row.Id == 1).ForShare().SingleAsync();
        _ = await second.Rows.Where(row => row.Id == 1).ForShare().SingleAsync();

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            second.Rows.Where(row => row.Id == 1).ForUpdate().ToListAsync());

        Assert.Equal(PostgresErrorCodes.LockNotAvailable, error.SqlState);
    }
}
