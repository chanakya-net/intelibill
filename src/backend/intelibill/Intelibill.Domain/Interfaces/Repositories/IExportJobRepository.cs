using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Interfaces.Repositories;

public interface IExportJobRepository
{
    Task<ExportJob?> GetByIdForShopAsync(
        Guid shopId,
        Guid jobId,
        CancellationToken cancellationToken = default);

    Task<ExportJob?> GetByOperationKeyAsync(
        Guid shopId,
        string operationKey,
        CancellationToken cancellationToken = default);

    Task<int> CountActiveForShopAsync(
        Guid shopId,
        CancellationToken cancellationToken = default);

#pragma warning disable IB1004 // Preserve interface and implementation signatures.
    Task<(IReadOnlyList<ExportJob> Items, bool HasMore)> ListForShopAsync(
        Guid shopId,
        ExportJobState? state,
        ExportJobKind? kind,
        DateTimeOffset? cursorCreatedAt,
        Guid? cursorId,
        int limit,
        CancellationToken cancellationToken = default);
#pragma warning restore IB1004

    Task AddAsync(ExportJob job, CancellationToken cancellationToken = default);
}
