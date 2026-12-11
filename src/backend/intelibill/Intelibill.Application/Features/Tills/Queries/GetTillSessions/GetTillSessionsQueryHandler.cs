using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Features.Tills.Services;

namespace Intelibill.Application.Features.Tills.Queries.GetTillSessions;

public sealed class GetTillSessionsQueryHandler(TillReadService service)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public Task<ErrorOr<TillPage<TillSessionDto>>> HandleAsync(
        GetTillSessionsQuery query,
        CancellationToken ct) => service.SessionsAsync(
            query.ShopId,
            query.ActorUserId,
            query.State,
            query.BusinessDate,
            query.Page,
            query.PageSize,
            ct);
#pragma warning restore CA1062
}
