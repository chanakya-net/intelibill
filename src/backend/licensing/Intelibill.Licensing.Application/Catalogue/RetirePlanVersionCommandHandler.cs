using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Catalogue;

public sealed class RetirePlanVersionCommandHandler(ICatalogueDraftStore drafts, ICataloguePublicationStore store,
    ApplicationClock clock)
{
    public Task<ErrorOr<PlanRetirementView>> Handle(RetirePlanVersionCommand command, CancellationToken token)
    {
        var (caller, planId, versionId, request) = command;
        return drafts.InTransactionAsync<PlanRetirementView>(async ct =>
        {
            if (await AuthorizeAsync(caller, ct) is { } denied)
            {
                return denied;
            }

            var reason = request?.Reason?.Trim();
            if (request is not { Confirmed: true, ExpectedVersion: > 0 } || request.OperationKey == Guid.Empty
                || planId == Guid.Empty || versionId == Guid.Empty || reason is not { Length: > 0 and <= 500 }
                || reason.Any(char.IsControl))
            {
                return Errors.Catalogue.RetirementInvalid;
            }

            await store.LockOperationAsync(caller.AdminId, request.OperationKey, ct);
            if (await AuthorizeAsync(caller, ct) is { } expired)
            {
                return expired;
            }

            var previous = await store.ReadRetirementAsync(caller.AdminId, request.OperationKey, ct);
            if (previous is not null)
            {
                return previous.PlanId == planId && previous.VersionId == versionId
                    && previous.ExpectedVersion == request.ExpectedVersion && previous.Reason == reason
                    ? PlanRetirementViews.View(previous) : Errors.Catalogue.RetirementConflict;
            }

            var (plan, _) = await drafts.LockPlanAsync(planId, ct);
            var published = await store.LockPublishedPlanAsync(planId, ct);
            if (await AuthorizeAsync(caller, ct) is { } stale)
            {
                return stale;
            }

            if (plan is null || published?.Id != versionId || published.Revision != request.ExpectedVersion)
            {
                return Errors.Catalogue.RetirementConflict;
            }

            var now = clock.Time.GetUtcNow();
            var evidence = published.Retire(caller.AdminId, request.OperationKey, reason, now);
            drafts.Add(evidence);
            // Only a public plan has an offer, and a retired public plan never keeps it listed.
            if (plan.Kind != PlanKind.Custom)
            {
                await store.FlushAsync(ct);
                drafts.Add(new WithdrawnCatalogueOffer(versionId));
                await store.MarkPublicCatalogueChangedAsync(published.Source == CatalogueSource.DevelopmentFixture, ct);
            }
            return PlanRetirementViews.View(evidence);
        }, token);
    }

    private Task<Error?> AuthorizeAsync(AdminSessionCaller caller, CancellationToken token) =>
        CatalogueAuthority.EnterAsync(drafts, caller, clock.Time, token, recentMfa: true);
}
