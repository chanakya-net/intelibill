using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Catalogue;

public sealed class PublishPlanVersionHandler(ICatalogueDraftStore drafts, ICataloguePublicationStore store,
    ICataloguePublicationApproval approval, CataloguePublicationOperation operation, TimeProvider clock)
{
    public Task<ErrorOr<CataloguePublicationView>> PrepareAsync(AdminSessionCaller caller, Guid planId, Guid versionId,
        PrepareCataloguePublication? request, CancellationToken token) => operation.PrepareAsync(caller, planId,
        versionId, request, async (preparation, ct) =>
        {
            var trial = await store.LockPublishedTrialAsync(ct);
            var (plan, draft) = await drafts.LockPlanAsync(planId, ct);
            var result = PlanPublicationSnapshots.Snapshot(approval, preparation, plan, draft, trial);
            return result.IsError ? result.Errors : result.Value.Json;
        }, token);

    public Task<ErrorOr<CataloguePublicationView>> ConfirmAsync(AdminSessionCaller caller, Guid planId, Guid versionId,
        ConfirmCataloguePublication? request, CancellationToken token) => operation.ConfirmAsync(caller, planId,
        versionId, request, (prepared, ct) => PublishAsync(caller, prepared, ct), token);

    private async Task<ErrorOr<DateTimeOffset>> PublishAsync(AdminSessionCaller caller, CataloguePreparation prepared,
        CancellationToken token)
    {
        var trial = await store.LockPublishedTrialAsync(token);
        var planId = prepared.PlanId!.Value;
        var (plan, draft) = await drafts.LockPlanAsync(planId, token);
        var previous = await store.LockPublishedPlanAsync(planId, token);
        if (await operation.AuthorizeAsync(caller, token) is { } expired) return expired;
        var snapshot = PlanPublicationSnapshots.Snapshot(approval, prepared, plan, draft, trial);
        if (snapshot.IsError || snapshot.Value.Json != prepared.Snapshot) return CataloguePublicationErrors.Conflict;
        var now = clock.GetUtcNow();
        previous?.RetireFor(draft!, caller.AdminId, now);
        await store.FlushAsync(token);
        drafts.Add(draft!.Publish(prepared, trial!, now));
        // A public plan is never published without its offer; the offer may be written only once the version is published.
        if (plan!.Kind != PlanKind.Custom)
        {
            await store.FlushAsync(token);
            var terms = snapshot.Value.Terms;
            await store.MarkPublicCatalogueChangedAsync(terms.DevelopmentFixture, token);
            drafts.Add(new PublishedCatalogueOffer(terms.PlanId, terms.VersionId, terms.VersionNumber,
                terms.DevelopmentFixture, JsonSerializer.Serialize(terms, CataloguePublicationOperation.Json)));
        }
        return now;
    }
}
