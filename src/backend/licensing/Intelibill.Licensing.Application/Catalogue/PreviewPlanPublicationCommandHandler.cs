using ErrorOr;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>
/// Prepares the publication of a plan draft: its approved snapshot, bound to the published trial policy, under the
/// trial's and the plan's locks.
/// </summary>
public sealed class PreviewPlanPublicationCommandHandler(ICatalogueDraftStore drafts, ICataloguePublicationStore store,
    ICataloguePublicationApproval approval, CataloguePublicationOperation operation)
{
    public Task<ErrorOr<CataloguePublicationView>> Handle(PreviewPlanPublicationCommand command, CancellationToken token)
    {
        var (caller, planId, versionId, request) = command;
        return operation.PrepareAsync(caller, planId, versionId, request, async (preparation, ct) =>
        {
            var trial = await store.LockPublishedTrialAsync(ct);
            var (plan, draft) = await drafts.LockPlanAsync(planId, ct);
            var result = PlanPublicationSnapshots.Snapshot(approval, preparation, plan, draft, trial);
            return result.IsError ? result.Errors : result.Value.Json;
        }, token);
    }
}
