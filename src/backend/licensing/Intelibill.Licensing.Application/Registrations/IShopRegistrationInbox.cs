using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Registrations;

/// <summary>
/// Records a delivered shop registration once. A redelivery of the same registration answers its receipt again; null
/// means the registration conflicts with what is already recorded.
/// </summary>
public interface IShopRegistrationInbox
{
    Task<ShopRegistrationReceiptV1?> ReceiveAsync(ShopRegistrationV1 shop, string digest, CancellationToken ct);
}
