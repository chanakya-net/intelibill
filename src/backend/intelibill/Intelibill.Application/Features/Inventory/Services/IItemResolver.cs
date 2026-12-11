using ErrorOr;
using Intelibill.Domain.Entities;

namespace Intelibill.Application.Features.Inventory.Services;

public sealed class ItemResolutionContext
{
    internal Dictionary<string, Item> ByBarcode { get; } = [with(StringComparer.Ordinal)];
    internal Dictionary<string, Item> ByName { get; } = [with(StringComparer.Ordinal)];
}

public interface IItemResolver
{
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    Task<ErrorOr<Item>> ResolveAsync(
        Guid shopId,
        string name,
        string barcode,
        string? description,
        string uom,
        Guid actorUserId,
        ItemResolutionContext context,
        CancellationToken cancellationToken);
#pragma warning restore IB1004
}
