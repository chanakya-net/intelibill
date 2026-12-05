using Intelibill.Domain.Entities;

namespace Intelibill.Domain.Interfaces.Repositories;

public sealed record InventoryBatchPageFilter(
    Guid ShopId,
    int PageNumber,
    int PageSize,
    string? Search,
    bool? IsVoided,
    DateTimeOffset? From,
    DateTimeOffset? To,
    Guid? BatchId);

public sealed record InventoryBatchPage(IReadOnlyList<InventoryBatch> Items, int TotalCount, int PageNumber);
