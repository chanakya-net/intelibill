using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Events;
namespace Intelibill.Application.Features.Inventory.Events;

public sealed class InventoryStockChangedDomainHandler(IShopUpdatesNotifier notifier)
{
#pragma warning disable CA1062 // An early guard on event would change handler failure order.
    [LicenceAction(LicenceAction.InternalService)]
    public Task HandleAsync(InventoryStockChangedDomainEvent @event, CancellationToken cancellationToken) =>
        notifier.NotifyShopUpdateAsync("InventoryStockChanged", @event.ShopId, @event.ItemIds, @event.OccurredOn, cancellationToken);
#pragma warning restore CA1062
}
