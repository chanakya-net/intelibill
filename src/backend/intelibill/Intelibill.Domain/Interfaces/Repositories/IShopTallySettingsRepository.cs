using Intelibill.Domain.Entities;

namespace Intelibill.Domain.Interfaces.Repositories;

public interface IShopTallySettingsRepository
{
    Task<ShopTallySettings?> GetAsync(Guid shopId, CancellationToken ct = default);
    void Add(ShopTallySettings settings);
}
