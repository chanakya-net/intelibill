using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Events;

namespace Intelibill.Application.Features.Discounts.Events;

public sealed class DiscountRuleChangedDomainHandler(IShopUpdatesNotifier notifier)
{
#pragma warning disable CA1062 // An early guard on event would change handler failure order.
    [LicenceAction(LicenceAction.InternalService)]
    public Task HandleAsync(DiscountRuleChangedDomainEvent @event, CancellationToken cancellationToken)
    {
        return notifier.NotifyShopUpdateAsync(
            "DiscountRuleChanged",
            @event.ShopId,
            @event.DiscountRuleIds,
            @event.OccurredOn,
            cancellationToken);
    }
#pragma warning restore CA1062
}
