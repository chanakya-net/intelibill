using System.Data.Common;
using System.Runtime.ExceptionServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Intelibill.Shared.Web.Persistence;

/// <summary>
/// Persists only explicitly added statement rows on the caller's existing connection and transaction.
/// The caller retains ownership of the transaction, savepoints, audit staging and unrelated tracked work.
/// </summary>
public sealed class StatementWriteContext : DbContext
{
    private StatementWriteContext(DbContextOptions<StatementWriteContext> options) : base(options)
    {
        Database.AutoTransactionBehavior = AutoTransactionBehavior.Never;
        Database.AutoSavepointsEnabled = false;
    }

#pragma warning disable CA1062 // An explicit null guard on owner would change exception behavior.
    public static async Task<StatementWriteContext> CreateAsync(
        DbContext owner,
        DbContextOptions<StatementWriteContext> options,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var transaction = owner.Database.CurrentTransaction ?? throw new InvalidOperationException(
            "A statement write requires the caller's transaction.");
        var builder = new DbContextOptionsBuilder<StatementWriteContext>(options).UseModel(owner.Model);
        if (owner.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.LoggerFactory is { } loggerFactory)
        {
            builder.UseLoggerFactory(loggerFactory);
        }
        // Raw statements never consumed staged SaveChanges audits. Preserve only the owner's command pipeline.
        if (owner.GetService<IInterceptors>().Aggregate<IDbCommandInterceptor>() is { } commands)
        {
            builder.AddInterceptors(commands);
        }

        var context = new StatementWriteContext(builder.Options);
        try
        {
            context.Database.SetCommandTimeout(owner.Database.GetCommandTimeout());
            await context.Database.UseTransactionAsync(transaction.GetDbTransaction(), transaction.TransactionId, cancellationToken);
            return context;
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }
#pragma warning restore CA1062

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (error.InnerException is DbException databaseError)
        {
            // Existing statement callers classify the provider exception, including ReferenceInsert's savepoint retry.
            ExceptionDispatchInfo.Capture(databaseError).Throw();
            throw;
        }
    }
}
