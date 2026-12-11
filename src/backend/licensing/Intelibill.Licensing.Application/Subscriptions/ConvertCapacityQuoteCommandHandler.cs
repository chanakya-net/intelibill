using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

public sealed class ConvertCapacityQuoteCommandHandler(IBillingDelegationAccess access, ICapacityChangeQuoteStore changes,
    ICheckoutOrderStore orders, IPublishedCatalogueReader catalogue, ICataloguePublicationApproval approval, CheckoutClock clock)
{
    public Task<ErrorOr<CheckoutQuoteV1>> Handle(ConvertCapacityQuoteCommand message, CancellationToken ct)
    {
        var (proof, account, term, id, request) = message;
        return access.ExecuteAsync<CheckoutQuoteV1>(proof, async (_, token) =>
        {
            if (request.OperationKey == Guid.Empty || !CheckoutOrdersV1.IsHash(request.SnapshotHash))
            {
                return Errors.Billing.CheckoutInvalid;
            }
            // Reading the sealed quote requires a live billing owner under RLS, including on replay.
            if (await changes.PayableAsync(account, term, id, proof.ActorId, token) is not { } sealedQuote)
            {
                return Errors.Billing.CheckoutNotFound;
            }

            var (q, pin, revision) = sealedQuote;
            if (q.SnapshotHash != request.SnapshotHash)
            {
                return Errors.Billing.CheckoutSourceChanged;
            }

            var hash = CheckoutOrdersV1.Digest(CapacityIncreaseOrderV1.Rule, term, id, q.SnapshotHash);
            if (await orders.FindAsync(account, request.OperationKey, true, token) is { } reused)
            {
                return reused.ActorId == proof.ActorId && reused.RequestHash == hash
                    ? reused.Quote
                    : Errors.Billing.OperationPayloadMismatch;
            }
            // One order per reviewed quote even across tabs with different operation keys.
            if (await orders.FindAsync(account, id, false, token) is { } prior)
            {
                return prior.ActorId == proof.ActorId && prior.RequestHash == hash ? prior.Quote : Errors.Billing.OperationPayloadMismatch;
            }

            var now = BillingAccountRules.StorageInstant(clock.Time.GetUtcNow());
            if (now < q.CreatedAt || now >= q.ValidUntil)
            {
                return Errors.Billing.CheckoutExpired;
            }

            var live = await changes.SourceAsync(account, term, now, token);
            if (live is not { CompleteEvidence: true, Closed: false, Superseded: false } || live.Hash() != q.SourceHash ||
                live.Suspended != q.SuspensionDisclosed || await orders.SourceAsync(account, term, [], token) is not { } source ||
                approval.PublicFixtureFilter is not { } filter || await catalogue.ReadVersionAsync(proof.ReplayId,
                    q.TargetPlanVersionId, filter, true, token) is not { AvailableForNewPurchase: true, Terms: { } offer })
            {
                return Errors.Billing.CheckoutSourceChanged;
            }

            var order = Build(q, source, offer, pin, revision);
            if (!await orders.SaveAsync(order, source, (proof.ActorId, request.OperationKey, hash, proof.ReplayId), token))
            {
                return Errors.Billing.CheckoutSourceChanged;
            }

            var saved = await orders.FindAsync(account, order.OrderId, false, token);
            return saved is null ? Errors.Billing.CheckoutSourceChanged : saved.Quote;
        }, ct);
    }

    private static CheckoutQuoteV1 Build(CapacityChangeQuoteV1 q, CheckoutSource source, PublishedPlanTermsV1 offer,
        PaymentProviderPin pin, long revision)
    {
        var order = new CheckoutQuoteV1(q.AccountId, q.QuoteId, 1, q.TargetPlanId, q.TargetPlanVersionId, q.TargetPlanVersion,
            q.TargetPlanName, q.Period, q.TermId, q.TargetCapacity, q.TargetMemberAllowance, q.ShopCount, q.ShopHash,
            source.Hash(), q.AmountPaise!.Value, q.Currency, q.PriceBasis, offer.CustomerTermsVersion, offer.RefundPolicyVersion,
            q.BillingTimeZone, q.CalendarVersion, RenewalPolicy.Version, CapacityIncreaseOrderV1.Rule, q.IntervalStartsAt,
            q.PaidThrough, 0, q.AnchorLocal!, q.Ordinal!.Value, q.CreatedAt, q.ExpiresAt, q.DevelopmentFixture, "",
            Increase: new(q.SnapshotHash, CapacityChangeQuoteFactory.PinHash(pin), revision, source.Prior!.CapacityRevision));
        return order with { SnapshotHash = CheckoutOrdersV1.SnapshotHash(order) };
    }
}
