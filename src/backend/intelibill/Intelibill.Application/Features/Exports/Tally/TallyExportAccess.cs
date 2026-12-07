using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Exports.Tally;

public sealed class TallyExportAccess(IShopRepository shops)
{
    public async Task<Error?> ReadDenialAsync(Guid actor, Guid shopId, CancellationToken ct)
    {
        var role = await shops.GetActiveRoleAsync(actor, shopId, ct);
        return role switch
        {
            ShopRole.Owner or ShopRole.Manager => null,
            null => Errors.Shop.MembershipNotFound,
            _ => Errors.Export.UserIsNotOwnerOrManager,
        };
    }
}
