using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

public sealed record CapacityChangeQuoteCreation(CapacityChangeQuoteV1 Quote, bool Created);

/// <summary>
/// Freezes one capacity-increase preview under the owner's delegation, the account lock and live membership. A retry
/// with the same key, actor, term and payload returns the original quote unchanged, even after it expires.
/// </summary>
public sealed class CreateCapacityChangeQuoteCommandHandler(IBillingDelegationAccess access, ICapacityChangeQuoteStore store,
    IPublishedCatalogueReader catalogue, ICataloguePublicationApproval approval, IPaymentProviderSelection selection,
    IPaymentGatewayResolver gateways, CheckoutClock clock)
{
    public Task<ErrorOr<CapacityChangeQuoteCreation>> Handle(CreateCapacityChangeQuoteCommand message, CancellationToken ct)
    {
        var (proof, account, term, request) = message;
        return access.ExecuteAsync<CapacityChangeQuoteCreation>(proof, async (_, token) =>
        {
            if (!request.IsValid())
            {
                return Errors.Billing.CapacityChangeInvalid;
            }

            var hash = CapacityChangeQuotesV1.CreateHash(term, request);
            if (await store.FindAsync(account, request.OperationKey, token) is { } prior)
            {
                return prior.ActorId == proof.ActorId && prior.RequestHash == hash && prior.Quote.TermId == term
                    ? new CapacityChangeQuoteCreation(prior.Quote, false) : Errors.Billing.OperationPayloadMismatch;
            }

            var now = BillingAccountRules.StorageInstant(clock.Time.GetUtcNow());
            var source = await store.SourceAsync(account, term, now, token);
            var refusal = Refuse(source, request);
            if (refusal is { } error)
            {
                return error;
            }

            if (await TargetAsync(proof, request.TargetPlanVersionId, token) is not { } offer)
            {
                return Errors.Billing.CapacityChangeInvalid;
            }

            var built = await BuildAsync(account, source!, offer, request, now, token);
            if (built.IsError)
            {
                return built.Errors;
            }

            var (quote, pin, revision) = built.Value;
            if (!await store.SaveAsync(quote, source!, pin, revision, (proof.ActorId, request.OperationKey, hash, proof.ReplayId),
                    token))
            {
                return Errors.Billing.CapacityChangeSourceChanged;
            }

            var saved = await store.FindAsync(account, request.OperationKey, token);
            return saved is null ? Errors.Billing.DelegationUnavailable : new CapacityChangeQuoteCreation(saved.Quote, true);
        }, ct);
    }

    private static Error? Refuse(CapacityChangeSource? source, CreateCapacityChangeQuoteV1 request)
    {
        if (source is null)
        {
            return Errors.Billing.CapacityChangeNotFound;
        }

        if (source.Superseded || source.Capacity != request.ObservedCapacity || source.EndsAt != request.ObservedPaidThrough)
        {
            return Errors.Billing.CapacityChangeSourceChanged;
        }

        if (!source.CompleteEvidence || source.Closed || source.Shops.Length is 0 || source.Shops.Length > source.Capacity ||
            source.Shops.Any(s => s.Name.Length is 0 or > CheckoutOrdersV1.MaxShopName))
        {
            return Errors.Billing.CapacityChangeNeedsReview;
        }

        return source.Trial || source is { MemberAllowance: > 0, PricePaise: >= 0, Currency: "INR", PlanVersionId: not null }
            ? null : Errors.Billing.CapacityChangeNeedsReview;
    }

    private async Task<PublishedPlanTermsV1?> TargetAsync(VerifiedBillingDelegation proof, Guid version, CancellationToken ct) =>
        approval.PublicFixtureFilter is { } filter &&
        await catalogue.ReadVersionAsync(proof.ReplayId, version, filter, true, ct) is
        { AvailableForNewPurchase: true, Terms: { Kind: "single-shop" or "multi-shop" } offer }
            ? offer : null;

    private async Task<ErrorOr<(CapacityChangeQuoteV1, PaymentProviderPin?, long?)>> BuildAsync(Guid account,
        CapacityChangeSource source, PublishedPlanTermsV1 offer, CreateCapacityChangeQuoteV1 request, DateTimeOffset now,
        CancellationToken ct)
    {
        var period = source.Period ?? (offer.MonthlyPricePaise is not null ? "Month" : "Year");
        var target = TargetGross(offer, period, request.TargetCapacity);
        var priorAllowance = source.MemberAllowance ?? 0;
        // A trial converts to any full paid package at least as large; a paid term must strictly grow.
        var grows = source.Trial
            ? request.TargetCapacity >= source.Capacity && offer.MembersPerShop >= priorAllowance
            : CapacityChangeQuotePolicy.IsIncrease(source.Capacity, request.TargetCapacity, priorAllowance, offer.MembersPerShop);
        if (target is null || offer.Currency != "INR" || !grows)
        {
            return Errors.Billing.CapacityChangeInvalid;
        }

        var timing = CapacityChangeQuotePolicy.Timing(source.StartsAt, source.EndsAt, now, source.Trial, GraceEligible(source));
        if (timing == CapacityChangeTiming.NotStarted)
        {
            return Errors.Billing.CapacityChangeSourceChanged;
        }

        var draft = new CapacityChangeDraft(account, source, offer, period, request.TargetCapacity, target.Value, now);
        if (CapacityChangeQuotePolicy.ForTiming(timing) is { } deferred)
        {
            return (CapacityChangeQuoteFactory.Build(draft, deferred, null), null, null);
        }

        if (source.PricePaise is not { } purchased || ProrationPolicy.Prorate(new(purchased, target.Value, source.StartsAt,
                source.EndsAt, now)) is not { } proration)
        {
            return Errors.Billing.CapacityChangeNeedsReview;
        }

        var (decision, pin, revision) = await ProviderAsync(proration, ct);
        return (CapacityChangeQuoteFactory.Build(draft, CapacityChangeQuotePolicy.ForCharge(proration, decision), proration),
            pin, revision);
    }

    private static bool GraceEligible(CapacityChangeSource source) =>
        source.Basis == "Paid" && source.CancellationRevision % 2 == 0;

    private static long? TargetGross(PublishedPlanTermsV1 offer, string period, int capacity)
    {
        var monthly = period == "Month";
        var price = CheckoutQuotePolicy.Price(offer.IncludedShops, Math.Max(0, capacity - offer.IncludedShops), capacity,
            monthly ? offer.MonthlyPricePaise : offer.AnnualPricePaise,
            offer.ExtraShopsOffered ? monthly ? offer.ExtraShopMonthlyPricePaise : offer.ExtraShopAnnualPricePaise : null);
        return price is { } full && full.Capacity == capacity ? full.Amount : null;
    }

    /// <summary>Only a positive rounded charge consults the selected provider; the exact pin is frozen with it.</summary>
    private async Task<(ProviderAmountDecision, PaymentProviderPin?, long?)> ProviderAsync(ProrationResult proration,
        CancellationToken ct)
    {
        if (proration.ChargePaise <= 0)
        {
            return (ProviderAmountDecision.Unavailable, null, null);
        }

        var selected = await selection.SelectedAsync(false, ct);
        if (selected.Pin is not { } pin || gateways.ForPin(pin) is not { } gateway || gateway.Pin != pin ||
            !gateway.Capabilities.FullPaymentOnly)
        {
            return (ProviderAmountDecision.Unavailable, null, null);
        }

        if (gateway.SupportsAmount(proration.ChargePaise, "INR"))
        {
            return (ProviderAmountDecision.Supported, pin, selected.Revision);
        }

        var decision = gateway.MinimumAmountPaise("INR") is { } minimum && proration.ChargePaise < minimum
            ? ProviderAmountDecision.BelowMinimum : ProviderAmountDecision.Unsupported;
        return (decision, null, null);
    }
}
