using System.Data.Common;
using Intelibill.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Intelibill.Infrastructure.Data.Interceptors;

/// <summary>
/// Applies the tenant context once, when a transaction starts, for every statement inside it. Statements in the
/// transaction are left alone afterwards, so a shop a handler enters through <c>ITenantWriteScope</c> stays in force.
/// </summary>
internal sealed class TenantContextTransactionInterceptor(ICurrentSessionContext session) : DbTransactionInterceptor
{
    public override DbTransaction TransactionStarted(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result)
    {
        Apply(connection, result);
        return result;
    }

    public override async ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        await ApplyAsync(connection, result, cancellationToken);
        return result;
    }

    public override DbTransaction TransactionUsed(
        DbConnection connection,
        TransactionEventData eventData,
        DbTransaction result)
    {
        Apply(connection, result);
        return result;
    }

    public override async ValueTask<DbTransaction> TransactionUsedAsync(
        DbConnection connection,
        TransactionEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        await ApplyAsync(connection, result, cancellationToken);
        return result;
    }

    private void Apply(DbConnection connection, DbTransaction transaction)
    {
        using var command = Build(connection, transaction);
        // Raw SQL reason: PostgreSQL tenant settings must accompany this statement or transaction without leaking through pooled
        // connections.
        command.ExecuteNonQuery();
    }

    private async Task ApplyAsync(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = Build(connection, transaction);
        // Raw SQL reason: PostgreSQL tenant settings must accompany this statement or transaction without leaking through pooled
        // connections.
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private DbCommand Build(DbConnection connection, DbTransaction transaction)
    {
        // Raw SQL reason: PostgreSQL tenant settings must accompany this statement or transaction without leaking through pooled
        // connections.
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        // Raw SQL reason: PostgreSQL tenant settings must accompany this statement or transaction without leaking through pooled
        // connections.
        command.CommandText = TenantContextSql.Apply;
        TenantContextSql.AddParameters(command, session);
        return command;
    }
}
