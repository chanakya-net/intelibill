using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.SafeDiagnosticsConsumerRegressionTests;

public sealed class PostgresSessionSettingsTests(PostgresPersistenceFixture database) : IClassFixture<PostgresPersistenceFixture>
{
    private PersistenceTestDb CreateSut(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(database.ConnectionString, interceptors);

    [Fact]
    public async Task BatchSettings_AreParameterizedAndUseOneRoundTrip()
    {
        var capture = new PersistenceCommandCapture();
        await using var db = CreateSut(capture);
        await using var transaction = await db.Database.BeginTransactionAsync();
        const string sentinel = "tenant'; SELECT 1; --";

        await db.SetLocalConfigsAsync([("app.shared_tenant", sentinel), ("app.shared_actor", "actor")], CancellationToken.None);

        var sql = Assert.Single(capture.Commands);
        Assert.DoesNotContain(sentinel, sql, StringComparison.Ordinal);
        Assert.DoesNotContain("app.shared_tenant", sql, StringComparison.Ordinal);
        Assert.Equal(sentinel, await SettingAsync(db, "app.shared_tenant"));
        Assert.Equal("actor", await SettingAsync(db, "app.shared_actor"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalSettings_DoNotSurviveTransactionEnd(bool commit)
    {
        await using var db = CreateSut();
        await db.Database.OpenConnectionAsync();
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.SetLocalConfigAsync("app.shared_scope", "inside", CancellationToken.None);
            Assert.Equal("inside", await SettingAsync(db, "app.shared_scope"));
            if (commit)
            {
                await transaction.CommitAsync();
            }
            else
            {
                await transaction.RollbackAsync();
            }
        }

        Assert.True(string.IsNullOrEmpty(await SettingAsync(db, "app.shared_scope")));
    }

    [Fact]
    public async Task EmptyBatch_DoesNotSendSql()
    {
        var capture = new PersistenceCommandCapture();
        await using var db = CreateSut(capture);
        await using var transaction = await db.Database.BeginTransactionAsync();

        await db.SetLocalConfigsAsync([], CancellationToken.None);

        Assert.Empty(capture.Commands);
    }

    [Fact]
    public async Task NestedBudgets_RestoreExactPreviousTimeout()
    {
        await using var db = CreateSut();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.SetLocalConfigAsync("lock_timeout", "1700ms", CancellationToken.None);
        var original = await SettingAsync(db, "lock_timeout");

        await using (await db.EnterLockBudgetAsync(LockWait.Brief, CancellationToken.None))
        {
            Assert.Equal("3s", await SettingAsync(db, "lock_timeout"));
            await using (await db.EnterLockBudgetAsync(LockWait.Standard, CancellationToken.None))
            {
                Assert.Equal("5s", await SettingAsync(db, "lock_timeout"));
            }

            Assert.Equal("3s", await SettingAsync(db, "lock_timeout"));
        }

        Assert.Equal(original, await SettingAsync(db, "lock_timeout"));
    }

    [Fact]
    public async Task BudgetDisposal_IsIdempotentAndDoesNotRestoreIntoNewTransaction()
    {
        await using var db = CreateSut();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var budget = await db.EnterLockBudgetAsync(LockWait.Brief, CancellationToken.None);
        await budget.DisposeAsync();
        await db.SetLocalConfigAsync("lock_timeout", "1900ms", CancellationToken.None);
        await budget.DisposeAsync();
        Assert.Equal("1900ms", await SettingAsync(db, "lock_timeout"));
        var completedBudget = await db.EnterLockBudgetAsync(LockWait.Brief, CancellationToken.None);
        await transaction.CommitAsync();
        await using var nextTransaction = await db.Database.BeginTransactionAsync();
        await db.SetLocalConfigAsync("lock_timeout", "2100ms", CancellationToken.None);

        await completedBudget.DisposeAsync();

        Assert.Equal("2100ms", await SettingAsync(db, "lock_timeout"));
    }

    [Fact]
    public async Task BudgetDisposal_DoesNotHideOriginalErrorInAbortedTransaction()
    {
        await using var db = CreateSut();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.SetLocalConfigAsync("lock_timeout", "1700ms", CancellationToken.None);
        await transaction.CreateSavepointAsync("before_budget");

        var error = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var budget = await db.EnterLockBudgetAsync(LockWait.Brief, CancellationToken.None);
            await db.Database.ExecuteSqlAsync($"SELECT 1 / 0");
        });

        Assert.Equal(PostgresErrorCodes.DivisionByZero, error.SqlState);
        await transaction.RollbackToSavepointAsync("before_budget");
        Assert.Equal("1700ms", await SettingAsync(db, "lock_timeout"));
    }

    [Fact]
    public async Task CanceledBudgetEntry_DoesNotChangeTimeout()
    {
        await using var db = CreateSut();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.SetLocalConfigAsync("lock_timeout", "1700ms", CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.EnterLockBudgetAsync(LockWait.Brief, cancellation.Token));

        Assert.Equal("1700ms", await SettingAsync(db, "lock_timeout"));
    }

    [Fact]
    public async Task BudgetDisposal_RestoresTimeoutAfterCallerCancellation()
    {
        await using var db = CreateSut();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.SetLocalConfigAsync("lock_timeout", "1700ms", CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var budget = await db.EnterLockBudgetAsync(LockWait.Brief, cancellation.Token);
        await cancellation.CancelAsync();

        await budget.DisposeAsync();

        Assert.Equal("1700ms", await SettingAsync(db, "lock_timeout"));
    }

    [Fact]
    public async Task AdvisoryLocks_AreReleasedAtTransactionEnd()
    {
        await using var first = CreateSut();
        await using var second = CreateSut();
        await using var firstTransaction = await first.Database.BeginTransactionAsync();
        await using var secondTransaction = await second.Database.BeginTransactionAsync();
        await first.AcquireAdvisoryXactLockAsync(532178946L, CancellationToken.None);
        await first.AcquireHashedAdvisoryXactLockAsync("shared-key", CancellationToken.None);

        Assert.False(await TryAdvisoryLockAsync(second));
        Assert.False(await TryHashedAdvisoryLockAsync(second));
        await firstTransaction.CommitAsync();
        Assert.True(await TryAdvisoryLockAsync(second));
        Assert.True(await TryHashedAdvisoryLockAsync(second));
    }

    private static Task<string?> SettingAsync(DbContext db, string name) => db.Database
        .SqlQuery<string?>($"SELECT current_setting({name}, true) AS \"Value\"")
        .SingleAsync();

    private static Task<bool> TryAdvisoryLockAsync(DbContext db) => db.Database
        .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({532178946L}) AS \"Value\"")
        .SingleAsync();

    private static Task<bool> TryHashedAdvisoryLockAsync(DbContext db) => db.Database
        .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtextextended({"shared-key"}, 0)) AS \"Value\"")
        .SingleAsync();
}
