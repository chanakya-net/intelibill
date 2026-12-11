using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;
using static Intelibill.Licensing.Application.Trials.TrialExtensionFacts;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>The preview of a trial extension, read for the preview and again under the locks to confirm it.</summary>
internal static class TrialExtensionPreviews
{
    // An extension continues the account's own trial for the shop from its current end, at the next version
    // (the caller compared that version under the locks). A trial a paid fulfilment converted is never extended.
    internal static async Task<ErrorOr<TrialExtensionPreviewV1>> ReadAsync(
        ITrialExtensionStore store,
        ISubscriptionAccessFactsReader reader,
        TimeProvider lifecycleClock,
        (Guid Account, Guid Shop, long Version) target,
        TrialExtensionFacts facts,
        CancellationToken ct)
    {
        var (account, shop, version) = target;
        var affiliation = await store.ReadShopAsync(account, shop, ct);
        if (affiliation is null)
        {
            return Errors.TrialExtension.TrialNotFound;
        }

        var trialBase = await store.ReadBaseAsync(account, shop, ct);
        if (trialBase is null)
        {
            return Errors.TrialExtension.TrialNotFound;
        }

        if (trialBase.Converted)
        {
            return Errors.TrialExtension.NotEligible;
        }

        var coverage = await reader.ReadShopAsync(shop, ct);
        if (coverage is null || coverage.AccountId != account || coverage.Term is not { Trial: { } trial } term
            || term.TermId != trialBase.TermId)
        {
            return Errors.TrialExtension.TrialNotFound;
        }

        if (term.AccountId != account || !trialBase.Unpaid
            || SubscriptionStatusProjection.ToFacts(term).Evidence != TermEvidenceState.Complete)
        {
            return Errors.TrialExtension.NotEligible;
        }

        var at = SubscriptionStatusProjection.EvaluationInstant(lifecycleClock);
        var currentEnd = trialBase.CurrentEndsAt;
        if (!TrialExtensionPolicy.ValidEnd(facts.EndsAt, currentEnd, at))
        {
            return Errors.TrialExtension.EndNotLater;
        }

        var window = new TrialInterval(currentEnd > at ? currentEnd : at, facts.EndsAt);
        var overlaps = await store.ReadOverlapsAsync(account, shop, window, ct);
        var capReached = !TrialEligibilityPolicy.HasCapacity(
            overlaps.Select(row => new TrialInterval(row.StartsAt, row.EndsAt)).ToArray(), window, trial.AccountTrialCap);
        var hash = Hash(TrialExtensionPolicy.Version, account, shop, term.TermId, affiliation.AffiliationRequestId,
            version, Format(currentEnd), Format(facts.EndsAt), facts.Reason, facts.ReviewReference, overlaps, capReached);
        return new TrialExtensionPreviewV1(account, shop, affiliation.ShopName, term.TermId, Format(term.StartsAt),
            Format(term.EndsAt), Format(currentEnd), Format(facts.EndsAt), facts.Reason, facts.ReviewReference,
            version, hash, at, trial.AccountTrialCap, capReached);
    }
}
