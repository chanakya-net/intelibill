using System.Data;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Intelibill.SafeDiagnosticsConsumerRegressionTests;

public sealed class StatementWriteContextTests(PostgresPersistenceFixture database) : IClassFixture<PostgresPersistenceFixture>
{
    [Fact]
    public async Task InsertLeavesPendingWorkAndSaveInterceptorsUntouched()
    {
        var capture = new PersistenceCommandCapture();
        var saves = new SaveCapture();
        await using var owner = CreateSut(capture, saves);
        await using var transaction = await owner.Database.BeginTransactionAsync();
        var existing = await owner.Rows.SingleAsync(row => row.Id == 1);
        existing.Value = "pending";
        owner.Rows.Add(new PersistenceTestRow { Id = 8001, Value = "pending insert" });
        capture.Commands.Clear();
        await using (var statement = await CreateStatementAsync(owner))
        {
            statement.Add(new PersistenceTestRow { Id = 8002, Value = "statement" });
            Assert.Equal(1, await statement.SaveChangesAsync());
        }

        Assert.Equal(0, saves.Count);
        Assert.Single(capture.Commands);
        Assert.Equal(EntityState.Modified, owner.Entry(existing).State);
        Assert.Equal(EntityState.Added, owner.Entry(owner.Rows.Local.Single(row => row.Id == 8001)).State);
        Assert.Equal("initial", await owner.Rows.AsNoTracking().Where(row => row.Id == 1).Select(row => row.Value).SingleAsync());
        Assert.False(await owner.Rows.AsNoTracking().AnyAsync(row => row.Id == 8001));
        Assert.True(await owner.Rows.AsNoTracking().AnyAsync(row => row.Id == 8002));
        Assert.Equal(ConnectionState.Open, owner.Database.GetDbConnection().State);
        Assert.Same(transaction, owner.Database.CurrentTransaction);
        await transaction.RollbackAsync();
        Assert.False(await owner.Rows.AsNoTracking().AnyAsync(row => row.Id == 8002));
    }

    [Fact]
    public async Task FailedInsertPreservesProviderExceptionAndCallersSavepointRecovery()
    {
        await using var owner = CreateSut();
        await using var transaction = await owner.Database.BeginTransactionAsync();
        await transaction.CreateSavepointAsync("caller_insert");
        await using (var statement = await CreateStatementAsync(owner))
        {
            statement.Add(new PersistenceTestRow { Id = 1, Value = "duplicate" });
            var error = await Assert.ThrowsAsync<PostgresException>(() => statement.SaveChangesAsync());
            Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        }
        var aborted = await Assert.ThrowsAsync<PostgresException>(() => owner.Rows.AsNoTracking().CountAsync());
        Assert.Equal(PostgresErrorCodes.InFailedSqlTransaction, aborted.SqlState);
        await transaction.RollbackToSavepointAsync("caller_insert");
        await using (var statement = await CreateStatementAsync(owner))
        {
            statement.Add(new PersistenceTestRow { Id = 8003, Value = "retry" });
            Assert.Equal(1, await statement.SaveChangesAsync());
        }
        Assert.True(await owner.Rows.AsNoTracking().AnyAsync(row => row.Id == 8003));
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task CallerTransactionIsRequired()
    {
        await using var owner = CreateSut();
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateStatementAsync(owner));
        Assert.Equal(ConnectionState.Closed, owner.Database.GetDbConnection().State);
    }

    [Fact]
    public async Task CanceledEnlistmentDoesNotDisposeOwnersConnectionOrTransaction()
    {
        await using var owner = CreateSut();
        await using var transaction = await owner.Database.BeginTransactionAsync();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateStatementAsync(owner, cancellation.Token));
        Assert.Equal(ConnectionState.Open, owner.Database.GetDbConnection().State);
        Assert.Same(transaction, owner.Database.CurrentTransaction);
        Assert.True(await owner.Rows.AsNoTracking().AnyAsync());
    }

    private PersistenceTestDb CreateSut(params IInterceptor[] interceptors) => new(database.ConnectionString, interceptors);

    private static Task<StatementWriteContext> CreateStatementAsync(PersistenceTestDb owner, CancellationToken ct = default) =>
        StatementWriteContext.CreateAsync(owner,
            new DbContextOptionsBuilder<StatementWriteContext>().UseNpgsql(owner.Database.GetDbConnection()).Options, ct);

    private sealed class SaveCapture : SaveChangesInterceptor
    {
        internal int Count { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }
    }
}
