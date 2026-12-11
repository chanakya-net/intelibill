using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Intelibill.Shared.Web.Persistence;

/// <summary>
/// Applies the PostgreSQL lock clause to the final SELECT, after EF has composed limits and projections (including xmin).
/// Tagged queries must not use split queries or include unrelated tables: the clause locks all selected tables.
/// </summary>
public sealed partial class RowLockCommandInterceptor : DbCommandInterceptor, IQueryExpressionInterceptor
{
    public static RowLockCommandInterceptor Instance { get; } = new();

#pragma warning disable CA1062 // An explicit null guard on command and eventData would change exception behavior.
    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        ApplyLock(command, eventData);
        return result;
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on command and eventData would change exception behavior.
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        ApplyLock(command, eventData);
        return ValueTask.FromResult(result);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on command and eventData would change exception behavior.
    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result)
    {
        ApplyLock(command, eventData);
        return result;
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on command and eventData would change exception behavior.
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        ApplyLock(command, eventData);
        return ValueTask.FromResult(result);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on command and eventData would change exception behavior.
    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result)
    {
        ApplyLock(command, eventData);
        return result;
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on command and eventData would change exception behavior.
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ApplyLock(command, eventData);
        return ValueTask.FromResult(result);
    }
#pragma warning restore CA1062

    private static void ApplyLock(DbCommand command, CommandEventData eventData)
    {
        var statement = command.CommandText.AsSpan().TrimStart();
        string? clause = null;
        while (statement.StartsWith("--", StringComparison.Ordinal))
        {
            var end = statement.IndexOf('\n');
            var comment = (end < 0 ? statement : statement[..end]).TrimEnd();
            var candidate = RowLockSqlTags.Clause(comment);
            if (candidate is not null)
            {
                if (clause is not null && clause != candidate)
                {
                    throw new InvalidOperationException("A query cannot request conflicting row lock modes.");
                }

                clause = candidate;
            }

            statement = end < 0 ? [] : statement[(end + 1)..].TrimStart();
        }

        if (RowLockSqlTags.ContainsLockTag(statement))
        {
            throw new InvalidOperationException(
                "Row-lock tags must precede all SQL; register the lock interceptor before SQL-prepending interceptors.");
        }

        if (clause is null)
        {
            return;
        }

        if (!statement.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase)
            && !statement.StartsWith("SELECT\n", StringComparison.OrdinalIgnoreCase)
            && !statement.StartsWith("SELECT\r", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Row lock tags are supported only on SELECT commands.");
        }

        if (command.Transaction is null && eventData.Context?.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("PostgreSQL row locks require an explicit transaction.");
        }

        // Execution strategies may reuse an intercepted command after a transient failure.
        if (statement.TrimEnd().TrimEnd(';').TrimEnd().EndsWith(clause, StringComparison.Ordinal))
        {
            return;
        }

        // Raw SQL reason: EF has no PostgreSQL row-lock operator; append only a fixed clause selected by an exact query tag.
        command.CommandText = $"{command.CommandText.TrimEnd().TrimEnd(';')}\n{clause}";
    }

}
