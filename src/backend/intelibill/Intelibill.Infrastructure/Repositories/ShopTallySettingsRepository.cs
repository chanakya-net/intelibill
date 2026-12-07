using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class ShopTallySettingsRepository(ApplicationDbContext db) : IShopTallySettingsRepository
{
    public Task<ShopTallySettings?> GetAsync(Guid shopId, CancellationToken ct = default) =>
        db.Set<ShopTallySettings>().SingleOrDefaultAsync(settings => settings.ShopId == shopId, ct);

    public void Add(ShopTallySettings settings) =>
        db.Add(settings);
}
