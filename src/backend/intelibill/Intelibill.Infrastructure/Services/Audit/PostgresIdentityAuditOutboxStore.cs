using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Repositories;

namespace Intelibill.Infrastructure.Services.Audit;

internal interface IIdentityAuditOutboxStore
{
    Task<IReadOnlyList<PendingIdentityAuditUser>> ReadPendingUserPageAsync(
        Guid afterUserId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<IdentityAuditOutboxItem>> ReadBatchAsync(
        Guid userId,
        int maxBatchEvents,
        CancellationToken cancellationToken);

    Task DeleteShippedAsync(
        Guid userId,
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken);
}

/// <summary>
/// Runs the two short per-user transactions (tx A read, tx B delete) for
/// <see cref="IdentityAuditShipper"/> so no database transaction is ever held across Blob calls.
/// </summary>
internal sealed class PostgresIdentityAuditOutboxStore(
    ApplicationDbContext db,
    IdentityAuditOutboxRepository repository) : IIdentityAuditOutboxStore
{
    public async Task<IReadOnlyList<PendingIdentityAuditUser>> ReadPendingUserPageAsync(
        Guid afterUserId,
        CancellationToken cancellationToken) =>
        await repository.ReadPendingUserPageAsync(afterUserId, cancellationToken);

    public async Task<IReadOnlyList<IdentityAuditOutboxItem>> ReadBatchAsync(
        Guid userId,
        int maxBatchEvents,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var rows = await repository.ReadBatchAsync(userId, maxBatchEvents, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return rows;
    }

    public async Task DeleteShippedAsync(
        Guid userId,
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        await repository.DeleteShippedAsync(userId, ids, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }
}
