using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Features.Tills.Services;

namespace Intelibill.Application.Features.Tills.Queries.GetTillSession;

public sealed class GetTillSessionQueryHandler(TillReadService service)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public Task<ErrorOr<TillSessionDetailDto>> HandleAsync(
        GetTillSessionQuery query,
        CancellationToken ct) => service.SessionAsync(query.ShopId, query.ActorUserId, query.SessionId, query.Page, query.PageSize, ct);
#pragma warning restore CA1062
}
