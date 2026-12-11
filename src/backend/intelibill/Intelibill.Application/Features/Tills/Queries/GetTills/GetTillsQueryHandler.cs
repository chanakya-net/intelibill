using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Features.Tills.Services;

namespace Intelibill.Application.Features.Tills.Queries.GetTills;

public sealed class GetTillsQueryHandler(TillReadService service)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public Task<ErrorOr<IReadOnlyList<TillDto>>> HandleAsync(
        GetTillsQuery query,
        CancellationToken ct) => service.TillsAsync(query.ShopId, query.ActorUserId, ct);
#pragma warning restore CA1062
}
