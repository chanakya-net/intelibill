using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Events;

namespace Intelibill.Application.Features.Items.Events;

public sealed class ItemCreatedDomainHandler(IProductHubNotifier hubNotifier)
{
#pragma warning disable CA1062 // An early guard on event would change handler failure order.
    [LicenceAction(LicenceAction.InternalService)]
    public async Task HandleAsync(ItemCreatedDomainEvent @event, CancellationToken cancellationToken)
    {
        await hubNotifier.NotifyProductCreatedAsync(
            @event.ItemId,
            @event.Barcode,
            @event.Name,
            @event.ShopId,
            cancellationToken);
    }
#pragma warning restore CA1062
}
