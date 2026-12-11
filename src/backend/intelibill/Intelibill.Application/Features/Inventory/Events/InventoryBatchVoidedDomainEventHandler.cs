using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Events;

namespace Intelibill.Application.Features.Inventory.Events;

public sealed class InventoryBatchVoidedDomainHandler(IShopUpdatesNotifier notifier)
{
#pragma warning disable CA1062 // An early guard on event would change handler failure order.
    [LicenceAction(LicenceAction.InternalService)]
    public Task HandleAsync(InventoryBatchVoidedDomainEvent @event, CancellationToken cancellationToken)
    {
        return notifier.NotifyShopUpdateAsync(
            "InventoryBatchVoided",
            @event.ShopId,
            [@event.ItemId],
            @event.OccurredOn,
            cancellationToken);
    }
#pragma warning restore CA1062
}
