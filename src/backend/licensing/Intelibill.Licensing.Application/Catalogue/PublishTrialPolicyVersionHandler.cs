using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Catalogue;

public sealed class PublishTrialPolicyVersionHandler(ICatalogueDraftStore drafts, ICataloguePublicationStore store,
    ICataloguePublicationApproval approval, CataloguePublicationOperation operation, TimeProvider clock)
{
    public Task<ErrorOr<CataloguePublicationView>> PrepareAsync(AdminSessionCaller caller, Guid id,
        PrepareCataloguePublication? request, CancellationToken token) => operation.PrepareAsync(caller, null, id, request,
        async (preparation, ct) =>
        {
            var draft = await drafts.LockTrialDraftAsync(ct);
            return TrialPolicyPublicationSnapshots.Snapshot(approval, draft, preparation);
        }, token);

    public Task<ErrorOr<CataloguePublicationView>> ConfirmAsync(AdminSessionCaller caller, Guid id,
        ConfirmCataloguePublication? request, CancellationToken token) => operation.ConfirmAsync(caller, null, id, request,
        (prepared, ct) => PublishAsync(caller, prepared, ct), token);

    private async Task<ErrorOr<DateTimeOffset>> PublishAsync(AdminSessionCaller caller, CataloguePreparation prepared,
        CancellationToken token)
    {
        var draft = await drafts.LockTrialDraftAsync(token);
        var previous = await store.LockPublishedTrialAsync(token);
        if (await operation.AuthorizeAsync(caller, token) is { } expired) return expired;
        var snapshot = TrialPolicyPublicationSnapshots.Snapshot(approval, draft, prepared);
        if (snapshot.IsError || snapshot.Value != prepared.Snapshot) return CataloguePublicationErrors.Conflict;
        var now = clock.GetUtcNow();
        previous?.RetireFor(draft!, caller.AdminId, now);
        await store.FlushAsync(token);
        drafts.Add(draft!.Publish(prepared, now));
        return now;
    }
}
