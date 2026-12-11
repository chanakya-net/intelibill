using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Intelibill.Shared.Web.Persistence;

/// <summary>
/// How long a transaction waits for a row or advisory lock before PostgreSQL gives up
/// (<c>lock_timeout</c>). A lock held longer than this is treated as an unavailable store,
/// not as a reason to keep a request open.
/// </summary>
public sealed class DatabaseLockOptions
{
    public const string SectionName = "DatabaseLocks";

    /// <summary>Budget for short critical sections: fences, budgets, single-row claims.</summary>
    public TimeSpan Brief { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Budget for mutations that may wait behind a longer financial or stock write.</summary>
    public TimeSpan Standard { get; init; } = TimeSpan.FromSeconds(5);

    internal bool IsValid() =>
        Brief >= TimeSpan.FromMilliseconds(1) && Standard >= TimeSpan.FromMilliseconds(1)
        && Brief <= TimeSpan.FromMinutes(1) && Standard <= TimeSpan.FromMinutes(1);
}

public enum LockWait
{
    Brief,
    Standard,
}

public static class DatabaseLockTimeouts
{
    private static readonly DatabaseLockOptions Defaults = new();

#pragma warning disable CA1062 // An explicit null guard on configuration would change exception behavior.
    public static IServiceCollection AddDatabaseLockTimeouts(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DatabaseLockOptions>()
            .Bind(configuration.GetSection(DatabaseLockOptions.SectionName))
            .Validate(options => options.IsValid(), "DatabaseLocks budgets must be between 1 ms and 1 minute.")
            .ValidateOnStart();
        return services;
    }
#pragma warning restore CA1062

    /// <summary>
    /// The <c>lock_timeout</c> value for <paramref name="wait"/>, from the configuration of the
    /// host that created <paramref name="db"/>. A context built outside a host uses the defaults.
    /// </summary>
    public static string Value(DbContext db, LockWait wait)
    {
        var options = Resolve(db);
        var budget = wait == LockWait.Brief ? options.Brief : options.Standard;
        return $"{(long)Math.Ceiling(budget.TotalMilliseconds)}ms";
    }

    /// <summary>Sets <c>lock_timeout</c> for the rest of the current transaction.</summary>
    public static Task SetLockTimeoutAsync(this DbContext db, LockWait wait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        // Raw SQL reason: PostgreSQL lock_timeout is a transaction-local setting with no equivalent EF LINQ operator.
        return db.Database.ExecuteSqlAsync($"SELECT set_config('lock_timeout', {Value(db, wait)}, true)", cancellationToken);
    }

    /// <summary>Reads the current timeout without moving a caller-owned savepoint or restoring settings.</summary>
    public static Task<string> ReadLockTimeoutAsync(this DbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        // Raw SQL reason: PostgreSQL current_setting reads the caller's exact lock timeout, including nested custom budgets.
        return db.Database.SqlQuery<string>($"SELECT current_setting('lock_timeout') AS \"Value\"")
            .SingleAsync(cancellationToken);
    }

    /// <summary>Temporarily overrides the caller's timeout without owning a transaction or savepoint.</summary>
    public static async Task<IAsyncDisposable> EnterLockBudgetAsync(
        this DbContext db,
        LockWait wait,
        CancellationToken cancellationToken)
    {
        var transaction = PostgresTransactions.RequireTransaction(db);
        var previous = await db.ReadLockTimeoutAsync(cancellationToken);
        await db.SetLockTimeoutAsync(wait, cancellationToken);
        return new LockBudget(db, transaction, previous);
    }

    private sealed class LockBudget(DbContext db, IDbContextTransaction transaction, string previous) : IAsyncDisposable
    {
        private bool _disposed;

        public async ValueTask DisposeAsync()
        {
            if (_disposed || db.Database.CurrentTransaction != transaction)
            {
                return;
            }

            _disposed = true;
            try
            {
                // Cancellation must not leak the temporary budget into the caller's still-open transaction.
                // Raw SQL reason: Restore the exact previous PostgreSQL transaction-local timeout when leaving the budget scope.
                await db.Database.ExecuteSqlAsync($"SELECT set_config('lock_timeout', {previous}, true)", CancellationToken.None);
            }
            catch (DbException error) when (error.SqlState == "25P02")
            {
                // PostgreSQL refuses all statements in an aborted transaction; rollback (owned by the caller) restores settings.
            }
        }
    }

    private static DatabaseLockOptions Resolve(DbContext db)
    {
        try
        {
            return db.GetService<IOptions<DatabaseLockOptions>>().Value;
        }
        catch (InvalidOperationException)
        {
            return Defaults;
        }
    }
}
