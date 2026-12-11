using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>Publishes a previewed trial policy draft once its one-time code is consumed.</summary>
public sealed class PublishTrialPolicyVersionCommandHandler(ICatalogueDraftStore drafts, ICataloguePublicationStore store,
    ICataloguePublicationApproval approval, CataloguePublicationOperation operation, ApplicationClock clock)
{
    public Task<ErrorOr<CataloguePublicationView>> Handle(PublishTrialPolicyVersionCommand command, CancellationToken token)
    {
        var (caller, id, request) = command;
        return operation.ConfirmAsync(caller, null, id, request, (prepared, ct) => PublishAsync(caller, prepared, ct), token);
    }

    private async Task<ErrorOr<DateTimeOffset>> PublishAsync(AdminSessionCaller caller, CataloguePreparation prepared,
        CancellationToken token)
    {
        var draft = await drafts.LockTrialDraftAsync(token);
        var previous = await store.LockPublishedTrialAsync(token);
        if (await operation.AuthorizeAsync(caller, token) is { } expired)
        {
            return expired;
        }

        var snapshot = TrialPolicyPublicationSnapshots.Snapshot(approval, draft, prepared);
        if (snapshot.IsError || snapshot.Value != prepared.Snapshot)
        {
            return Errors.Catalogue.PublicationConflict;
        }

        var now = clock.Time.GetUtcNow();
        previous?.RetireFor(draft!, caller.AdminId, now);
        await store.FlushAsync(token);
        drafts.Add(draft!.Publish(prepared, now));
        return now;
    }
}
