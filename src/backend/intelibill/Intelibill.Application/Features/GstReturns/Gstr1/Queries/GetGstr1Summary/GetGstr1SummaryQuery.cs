using ErrorOr;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using AppErrors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Queries.GetGstr1Summary;

public sealed record GetGstr1SummaryQuery(
    Guid ShopId,
    Guid ActorUserId,
    GstReturnType ReturnType,
    DateOnly PeriodStart);

public sealed class GetGstr1SummaryQueryHandler(
    IShopRepository shopRepository,
    IGstr1SummaryProvider summaryProvider)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<Gstr1SummaryDto>> HandleAsync(
        GetGstr1SummaryQuery query,
        CancellationToken cancellationToken)
    {
        var role = await shopRepository.GetActiveRoleAsync(query.ActorUserId, query.ShopId, cancellationToken);
        if (role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return AppErrors.GstReturn.OwnerOrManagerRequired;
        }

        return await summaryProvider.GetSummaryAsync(
            query.ShopId,
            query.ReturnType,
            query.PeriodStart,
            cancellationToken);
    }
#pragma warning restore CA1062
}
