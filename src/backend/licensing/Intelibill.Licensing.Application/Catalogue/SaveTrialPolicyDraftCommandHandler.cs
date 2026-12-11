using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Domain.Policies;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>Saves the single open trial policy draft (fixed 14 days, explicit caps).</summary>
public sealed class SaveTrialPolicyDraftCommandHandler(ICatalogueDraftStore store, ApplicationClock applicationClock,
    ICataloguePublicationApproval approval)
{
    private readonly TimeProvider clock = applicationClock.Time;

    public Task<ErrorOr<TrialDraftSaved>> Handle(SaveTrialPolicyDraftCommand command, CancellationToken token)
    {
        var (caller, request) = command;
        return store.InTransactionAsync<TrialDraftSaved>(async ct =>
        {
            if (await CatalogueAuthority.EnterAsync(store, caller, clock, ct) is { } denied)
            {
                return denied;
            }

            if (request is not { ExpectedVersion: >= 0 and var expected }
                || !CatalogueAuthority.ValidSource(expected, request.SourceVersionId, request.SourceExpectedVersion)
                || !CatalogueAuthority.ValidTarget(expected, request.ExpectedDraftVersionId))
            {
                return Errors.Catalogue.DraftInvalid;
            }

            var facts = new TrialPolicyFacts(request.ActiveMemberCap, request.MaxConcurrentTrialShops,
                request.TrialTermsVersion);
            if (CatalogueAuthority.ToError(CatalogueDraftRules.Check(facts)) is { } invalid)
            {
                return invalid;
            }

            var draft = await store.LockTrialDraftAsync(ct);
            if (await CatalogueAuthority.EnterAsync(store, caller, clock, ct) is { } expired)
            {
                return expired;
            }

            var now = clock.GetUtcNow();
            if (expected == 0)
            {
                if (draft is not null)
                {
                    return Errors.Catalogue.DraftVersionConflict;
                }

                var number = await store.NextTrialVersionNumberAsync(ct);
                var source = request.SourceVersionId is { } id ? await store.ReadTrialSourceAsync(id, ct) : null;
                if (number > 1 && (source is null || source.Revision != request.SourceExpectedVersion)
                    || number == 1 && request.SourceVersionId is not null)
                {
                    return Errors.Catalogue.DraftVersionConflict;
                }

                draft = source is null
                    ? TrialPolicyVersion.Draft(Guid.CreateVersion7(now), facts, caller.AdminId, now, approval.DraftSource)
                    : source.Successor(Guid.CreateVersion7(now), number, facts, caller.AdminId, now);
                store.Add(draft);
            }
            else
            {
                if (draft is null)
                {
                    return Errors.Catalogue.DraftNotFound;
                }

                if (!CatalogueAuthority.Targets(draft.Id, draft.Revision, request.ExpectedDraftVersionId, expected))
                {
                    return Errors.Catalogue.DraftVersionConflict;
                }

                draft.Revise(facts, caller.AdminId, now);
            }
            store.Add(CatalogueDraftChange.For(draft));
            return new TrialDraftSaved(new TrialDraftEnvelope(CatalogueDraftViews.ToView(draft)), expected == 0);
        }, token);
    }
}
