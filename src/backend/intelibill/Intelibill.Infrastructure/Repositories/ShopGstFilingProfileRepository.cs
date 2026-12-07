using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class ShopGstFilingProfileRepository(ApplicationDbContext db) : IShopGstFilingProfileRepository
{
    public async Task<IReadOnlyList<ShopGstFilingProfileRevision>> ListAsync(
        Guid shopId,
        CancellationToken cancellationToken = default)
    {
        return await db.ShopGstFilingProfileRevisions
            .AsNoTracking()
            .Where(revision => revision.ShopId == shopId)
            .OrderBy(revision => revision.Revision)
            .ToListAsync(cancellationToken);
    }

    public void Add(ShopGstFilingProfileRevision revision) =>
        db.ShopGstFilingProfileRevisions.Add(revision);
}
