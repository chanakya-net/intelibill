namespace Intelibill.Application.Features.Inventory.Queries.GetInventoryBatches;

public sealed record GetInventoryBatchesQuery(Guid UserId, Guid ShopId, BatchDirectoryRequest? Directory = null);

public sealed record BatchDirectoryRequest(
    int PageNumber,
    int PageSize,
    string? Search,
    bool? IsVoided,
    DateTimeOffset? From,
    DateTimeOffset? To,
    Guid? BatchId);
