using ErrorOr;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>Prepares the publication of the open trial policy draft: its approved snapshot, under the draft's lock.</summary>
public sealed class PreviewTrialPolicyPublicationCommandHandler(ICatalogueDraftStore drafts,
    ICataloguePublicationApproval approval, CataloguePublicationOperation operation)
{
    public Task<ErrorOr<CataloguePublicationView>> Handle(PreviewTrialPolicyPublicationCommand command,
        CancellationToken token)
    {
        var (caller, id, request) = command;
        return operation.PrepareAsync(caller, null, id, request, async (preparation, ct) =>
        {
            var draft = await drafts.LockTrialDraftAsync(ct);
            return TrialPolicyPublicationSnapshots.Snapshot(approval, draft, preparation);
        }, token);
    }
}
