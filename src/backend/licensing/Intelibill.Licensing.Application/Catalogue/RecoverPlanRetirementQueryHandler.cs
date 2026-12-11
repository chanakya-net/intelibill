using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Catalogue;

public sealed class RecoverPlanRetirementQueryHandler(ICatalogueDraftStore drafts, ICataloguePublicationStore store,
    ApplicationClock clock)
{
    public Task<ErrorOr<PlanRetirementView>> Handle(RecoverPlanRetirementQuery query, CancellationToken token)
    {
        var (caller, key) = query;
        return drafts.InTransactionAsync<PlanRetirementView>(async ct =>
        {
            if (await CatalogueAuthority.EnterAsync(drafts, caller, clock.Time, ct, recentMfa: true) is { } denied)
            {
                return denied;
            }

            var previous = await store.ReadRetirementAsync(caller.AdminId, key, ct);
            return previous is null ? Errors.Catalogue.RetirementNotFound : PlanRetirementViews.View(previous);
        }, token);
    }
}
