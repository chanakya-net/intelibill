using System.Globalization;
using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

public sealed record CheckoutQuoteCreation(CheckoutQuoteV1 Quote, bool Created);

public sealed class CreateCheckoutOrderCommandHandler(IBillingDelegationAccess access, ICheckoutOrderStore store,
    IPublishedCatalogueReader catalogue, ICataloguePublicationApproval approval,
    CheckoutClock clock)
{
    public Task<ErrorOr<CheckoutQuoteCreation>> Handle(CreateCheckoutOrderCommand message, CancellationToken ct)
    {
        var (proof, account, request) = message;
        return access.ExecuteAsync<CheckoutQuoteCreation>(proof, async (_, token) =>
        {
            if (!request.IsValid())
            {
                return Errors.Billing.CheckoutInvalid;
            }

            var hash = CheckoutOrdersV1.CreateHash(request);
            var prior = await store.FindAsync(account, request.OperationKey, byOperation: true, token);
            if (prior is not null)
            {
                if (prior.ActorId != proof.ActorId || prior.RequestHash != hash)
                {
                    return Errors.Billing.OperationPayloadMismatch;
                }

                return await store.MayAccessQuoteAsync(prior.Quote, proof.ActorId, token)
                    ? new CheckoutQuoteCreation(prior.Quote, false) : Errors.Billing.AccountAccessDenied;
            }
            if (request.ExpectedRevision != 1)
            {
                return Errors.Billing.CheckoutSourceChanged;
            }

            if (approval.PublicFixtureFilter is not { } filter ||
                await catalogue.ReadVersionAsync(proof.ReplayId, request.PlanVersionId, filter, true, token) is
                    not { AvailableForNewPurchase: true, Terms: { } offer })
            {
                return Errors.Billing.CheckoutInvalid;
            }

            var source = await store.SourceAsync(account, request.TermId, request.ShopIds!, token);
            var now = BillingAccountRules.StorageInstant(clock.Time.GetUtcNow());
            if (source?.Prior is { ActiveReductionId: not null } priorTerm &&
                (priorTerm.BlocksRestoredAccess || now < priorTerm.EndsAt + GracePolicy.EligiblePaidGrace))
            {
                return Errors.Billing.CheckoutSourceChanged;
            }

            if (source is null)
            {
                return Errors.Billing.CheckoutInvalid;
            }

            if (request.TermId is { } term && await ChangesPaidPackageAsync(source.Prior, offer, request.Period, now,
                    (proof.ReplayId, filter), token))
            {
                if (source.Prior?.DevelopmentFixture != offer.DevelopmentFixture)
                {
                    return Errors.Billing.CheckoutInvalid;
                }

                source = await store.BindPlanSwitchAsync(account, term, source, now, token);
                if (source is null)
                {
                    return Errors.Billing.CheckoutInvalid;
                }
            }
            return await CreateQuoteAsync(message, source, offer, hash, now, token);
        }, ct);
    }

    private async Task<ErrorOr<CheckoutQuoteCreation>> CreateQuoteAsync(
        CreateCheckoutOrderCommand message,
        CheckoutSource source,
        PublishedPlanTermsV1 offer,
        string hash,
        DateTimeOffset now,
        CancellationToken token)
    {
        var (proof, account, request) = message;
        var result = BuildQuote(account, offer, request, source, now);
        if (result.IsError)
        {
            return result.Errors;
        }

        var quote = result.Value;
        if (!await store.MayAccessQuoteAsync(quote, proof.ActorId, token))
        {
            return Errors.Billing.AccountAccessDenied;
        }

        if (CheckoutRenewalPolicy.IsRenewal(quote) && await store.ReplacementAsync(account, request.TermId!.Value,
                (quote.Capacity, quote.MembersPerShop), quote.PreviewStartsAt, now, token) is { } replacement)
        {
            quote = quote with { Replacement = replacement, ShopHash = CheckoutOrdersV1.ShopHash(source.OrderShopIds(replacement)) };
            quote = quote with { SnapshotHash = CheckoutOrdersV1.SnapshotHash(quote) };
        }
        if (await store.HasConflictingPaidCoverageAsync(account, source.OrderShopIds(quote.Replacement),
                request.TermId, quote.PreviewStartsAt, quote.PreviewEndsAt, token))
        {
            return Errors.Billing.CheckoutInvalid;
        }

        if (!await store.SaveAsync(quote, source, (proof.ActorId, request.OperationKey, hash, proof.ReplayId), token))
        {
            return Errors.Billing.CheckoutSourceChanged;
        }

        var saved = await store.FindAsync(account, quote.OrderId, false, token);
        return saved is null ? Errors.Billing.CheckoutSourceChanged : new CheckoutQuoteCreation(saved.Quote, true);
    }

    private async Task<bool> ChangesPaidPackageAsync(
        CheckoutRenewalSource? prior,
        PublishedPlanTermsV1 offer,
        string period,
        DateTimeOffset now,
        (Guid Replay, bool Fixture) publication,
        CancellationToken ct)
    {
        var (replay, fixture) = publication;
        if (prior is null || now >= prior.EndsAt)
        {
            return false;
        }

        if (prior.Period != period || offer.IncludedShops > prior.Capacity)
        {
            return true;
        }

        if (prior.PlanVersionId is not { } version || version == offer.VersionId)
        {
            return false;
        }

        var original = await catalogue.ReadVersionAsync(replay, version, fixture, false, ct);
        return original?.Terms.PlanId != offer.PlanId;
    }

    private static ErrorOr<CheckoutQuoteV1> BuildQuote(Guid account, PublishedPlanTermsV1 offer, CreateCheckoutQuoteV1 request,
        CheckoutSource source, DateTimeOffset now)
    {
        var monthly = request.Period == "Month";
        var named = source.Shops.Length;
        var switchPlan = source.Prior?.SwitchFundingPaise is not null;
        var price = PackagePrice(offer, request, source, monthly, named, switchPlan);
        if (price is not { } full || offer.Kind is not ("single-shop" or "multi-shop") ||
            (source.Prior is not null && request.ExtraShops != 0) || (!switchPlan && named > full.Capacity) ||
            source.Shops.Any(s => s.AppliedAt > now || s.Name.Length is 0 or > CheckoutOrdersV1.MaxShopName))
        {
            return Errors.Billing.CheckoutInvalid;
        }

        CheckoutPlanSwitchV1? change = null;
        if (switchPlan)
        {
            change = CheckoutPlanSwitchPolicy.Price(source, full.Amount, now);
            if (change is null)
            {
                return Errors.Billing.CheckoutInvalid;
            }

            if (change.CreditPaise >= full.Amount)
            {
                return Errors.Billing.CheckoutCreditCoversPrice;
            }

            if (!CheckoutPlanSwitchPolicy.CarriesPackage(source, full.Capacity, offer.MembersPerShop))
            {
                return Errors.Billing.CheckoutInvalid;
            }
        }
        var period = monthly ? BillingPeriod.Month : BillingPeriod.Year;
        var dates = switchPlan
            ? RenewalPolicy.DetermineTerm(new(period, now, RoundFreshStartUp: true))
            : Preview(request, source, full.Capacity, now);
        if (dates is not
            {
                Anchor: { } anchor, Ordinal: { } ordinal,
                StartsAt: { } starts, EndsAt: { } ends
            })
        {
            return Errors.Billing.CheckoutInvalid;
        }

        var quote = new CheckoutQuoteV1(account, Guid.NewGuid(), 1, offer.PlanId, offer.VersionId, offer.VersionNumber, offer.Name,
            request.Period, request.TermId, full.Capacity, offer.MembersPerShop, source.Shops.Length,
            CheckoutOrdersV1.ShopHash(source.Shops.Select(s => s.ShopId)),
            switchPlan ? source.PlanSwitchHash() : source.Hash(), full.Amount - (change?.CreditPaise ?? 0), offer.Currency,
            offer.PriceBasis, offer.CustomerTermsVersion, offer.RefundPolicyVersion, BillingCalendar.Zone, BillingCalendar.Version,
            RenewalPolicy.Version, switchPlan ? CheckoutPlanSwitchV1.Rule : dates.Start.ToString(), starts, ends, dates.IncludedGraceDays,
            anchor.LocalStart.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            ordinal, now, now + CheckoutQuotePolicy.Lifetime, offer.DevelopmentFixture, string.Empty,
            FreshStart: switchPlan || dates.Start == RenewalStart.PriorPaidThrough ? null : source.FreshStart(), PlanSwitch: change);
        return quote with { SnapshotHash = CheckoutOrdersV1.SnapshotHash(quote) };
    }

    private static (int Capacity, long Amount)? PackagePrice(
        PublishedPlanTermsV1 offer,
        CreateCheckoutQuoteV1 request,
        CheckoutSource source,
        bool monthly,
        int named,
        bool switchPlan)
    {
        var chargedCapacity = source.Prior?.Capacity ?? named;
        if (switchPlan && !offer.ExtraShopsOffered)
        {
            chargedCapacity = offer.IncludedShops;
        }

        var extras = source.Prior is null ? request.ExtraShops : Math.Max(0, chargedCapacity - offer.IncludedShops);
        return CheckoutQuotePolicy.Price(offer.IncludedShops, extras, chargedCapacity,
            monthly ? offer.MonthlyPricePaise : offer.AnnualPricePaise,
            offer.ExtraShopsOffered ? monthly ? offer.ExtraShopMonthlyPricePaise : offer.ExtraShopAnnualPricePaise : null);
    }

    private static RenewalDecision? Preview(CreateCheckoutQuoteV1 request, CheckoutSource source, int capacity, DateTimeOffset now)
    {
        var period = request.Period == "Month" ? BillingPeriod.Month : BillingPeriod.Year;
        if (source.Prior is not { } prior)
        {
            return RenewalPolicy.DetermineTerm(new(period, now, RoundFreshStartUp: true));
        }

        if (prior.Basis != "Paid" || prior.Period != request.Period || prior.Capacity != capacity ||
            prior.CalendarVersion != BillingCalendar.Version || prior.AccessPolicyVersion != GracePolicy.Version ||
            (prior.StartsAt > now && !prior.Renewed) || prior.CancellationRevision % 2 == 1 ||
            source.Shops.Any(s => !ValidCoverageEnd(s, prior)))
        {
            return null;
        }

        var anchor = new BillingAnchor(prior.AnchorLocal, BillingCalendar.Zone, period);
        if (BillingCalendar.TryBoundary(anchor, prior.Ordinal) != prior.StartsAt ||
            BillingCalendar.TryBoundary(anchor, prior.Ordinal + 1) != prior.EndsAt ||
            BillingCalendar.TryBoundary(anchor, prior.Ordinal + 2) is null)
        {
            return null;
        }

        var decision = RenewalPolicy.DetermineTerm(new(period, now, SubscriptionBasis.Paid, prior.EndsAt, anchor, prior.Ordinal,
            RestoredAccessAt: now, RoundFreshStartUp: true, RefundAccessEndsAt: prior.RefundAccessEndsAt));
        if (prior.ActiveReductionId is not null &&
            (decision.Start != RenewalStart.RestoredAccess || prior.BlocksRestoredAccess))
        {
            return null;
        }

        return decision;
    }

    private static bool ValidCoverageEnd(CheckoutSourceShop shop, CheckoutRenewalSource prior) =>
        prior.RefundAccessEndsAt is null
            ? shop.CoverageEndsAt == prior.EndsAt
            : shop.CoverageEndsAt is { } end && end > prior.StartsAt && end <= prior.EndsAt;
}
