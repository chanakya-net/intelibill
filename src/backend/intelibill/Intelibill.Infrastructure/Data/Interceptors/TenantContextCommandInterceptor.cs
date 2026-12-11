using System.Data.Common;
using Intelibill.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Intelibill.Infrastructure.Data.Interceptors;

/// <summary>
/// Sends the tenant context in the same round trip as every statement that runs outside a transaction. PostgreSQL
/// runs the two as one implicit transaction, so the context covers that statement and is gone when it finishes.
/// The context statement returns one row; each hook below steps past it so the caller sees only its own result.
/// Statements inside a transaction are covered by <see cref="TenantContextTransactionInterceptor"/>.
/// </summary>
internal sealed class TenantContextCommandInterceptor(ICurrentSessionContext session) : DbCommandInterceptor
{
    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        Prepend(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Prepend(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        if (CarriesContext(command))
        {
            result.NextResult();
        }

        return result;
    }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        if (CarriesContext(command))
        {
            await result.NextResultAsync(cancellationToken);
        }

        return result;
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result)
    {
        Prepend(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Prepend(command, eventData);
        return ValueTask.FromResult(result);
    }

    // A scalar read returns the first value of the first result, which would be the context row. Read it here.
    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result)
    {
        if (!Prepend(command, eventData))
        {
            return result;
        }

        // Raw SQL reason: PostgreSQL tenant settings must accompany this statement or transaction without leaking through pooled
        // connections.
        using var reader = command.ExecuteReader();
        reader.NextResult();
        return InterceptionResult<object>.SuppressWithResult(reader.Read() ? reader.GetValue(0) : null!);
    }

    public override async ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        if (!Prepend(command, eventData))
        {
            return result;
        }

        // Raw SQL reason: PostgreSQL tenant settings must accompany this statement or transaction without leaking through pooled
        // connections.
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.NextResultAsync(cancellationToken);
        var value = await reader.ReadAsync(cancellationToken) ? reader.GetValue(0) : null!;
        return InterceptionResult<object>.SuppressWithResult(value);
    }

    /// <summary>True when the command now starts with the context statement.</summary>
    private bool Prepend(DbCommand command, CommandEventData eventData)
    {
        if (command.Transaction is not null || eventData.Context?.Database.CurrentTransaction is not null)
        {
            return false;
        }

        if (CarriesContext(command))
        {
            return true;
        }

        // Raw SQL reason: PostgreSQL tenant settings must accompany this statement or transaction without leaking through pooled
        // connections.
        command.CommandText = TenantContextSql.Apply + ";\n" + command.CommandText;
        TenantContextSql.AddParameters(command, session);
        return true;
    }

    private static bool CarriesContext(DbCommand command) => command.Parameters.Contains(TenantContextSql.UserParameter);
}
