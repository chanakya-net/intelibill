using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Repositories;

namespace Intelibill.Infrastructure.Services.Audit;

internal interface IAuditOutboxStore
{
    Task<IReadOnlyList<PendingAuditShop>> ReadPendingShopPageAsync(
        Guid afterShopId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AuditOutboxItem>> ReadBatchAsync(
        Guid shopId,
        int maxBatchEvents,
        CancellationToken cancellationToken);

    Task DeleteShippedAsync(
        Guid shopId,
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken);
}

/// <summary>
/// Runs the two short per-shop transactions (tx A read, tx B delete) for <see cref="AuditShipper"/>
/// so no database transaction is ever held across Blob or Table network calls.
/// </summary>
internal sealed class PostgresAuditOutboxStore(
    ApplicationDbContext db,
    ITenantWriteScope tenantScope,
    AuditOutboxRepository repository) : IAuditOutboxStore
{
    public async Task<IReadOnlyList<PendingAuditShop>> ReadPendingShopPageAsync(
        Guid afterShopId,
        CancellationToken cancellationToken) =>
        await repository.ReadPendingShopPageAsync(afterShopId, cancellationToken);

    public async Task<IReadOnlyList<AuditOutboxItem>> ReadBatchAsync(
        Guid shopId,
        int maxBatchEvents,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await tenantScope.EnterAsync(shopId, cancellationToken);

        var rows = await repository.ReadBatchAsync(shopId, maxBatchEvents, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return rows;
    }

    public async Task DeleteShippedAsync(
        Guid shopId,
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await tenantScope.EnterAsync(shopId, cancellationToken);

        await repository.DeleteShippedAsync(shopId, ids, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }
}
