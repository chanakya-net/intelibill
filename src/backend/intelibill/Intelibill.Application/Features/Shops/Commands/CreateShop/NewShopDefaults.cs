using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.Commands.CreateShop;

public sealed class NewShopDefaults(
    ISupplierRepository suppliers,
    IExpiryPolicyRepository expiryPolicies,
    IShopSetupPreferencesRepository setupPreferences)
{
    internal async Task InitializeAsync(Guid shopId, Guid ownerId, DateTimeOffset now, CancellationToken ct)
    {
        await suppliers.AddAsync(Supplier.CreateUnknownSystemSupplier(shopId), ct);
        await expiryPolicies.InitializeAsync(shopId, ownerId, now, ct);
        setupPreferences.Add(ShopSetupPreferences.Create(shopId, showOnStartup: true));
    }
}
