using ErrorOr;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>Reads the single open trial policy draft, if there is one.</summary>
public sealed class ReadTrialPolicyDraftQueryHandler(ICatalogueDraftStore store, ApplicationClock clock)
{
    public Task<ErrorOr<TrialDraftEnvelope>> Handle(ReadTrialPolicyDraftQuery query, CancellationToken token) =>
        store.InTransactionAsync<TrialDraftEnvelope>(async ct =>
        {
            if (await CatalogueAuthority.EnterAsync(store, query.Caller, clock.Time, ct) is { } denied)
            {
                return denied;
            }

            var draft = await store.ReadTrialDraftAsync(ct);
            return new TrialDraftEnvelope(draft is null ? null : CatalogueDraftViews.ToView(draft));
        }, token);
}
