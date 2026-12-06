using Intelibill.Domain.Entities;

namespace Intelibill.Domain.Interfaces.Repositories;

public interface IShopGstFilingProfileRepository
{
    Task<IReadOnlyList<ShopGstFilingProfileRevision>> ListAsync(Guid shopId, CancellationToken cancellationToken = default);

    void Add(ShopGstFilingProfileRevision revision);
}
