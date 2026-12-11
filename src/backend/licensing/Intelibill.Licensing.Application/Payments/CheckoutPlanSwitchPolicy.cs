using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

internal static class CheckoutPlanSwitchPolicy
{
    internal static CheckoutPlanSwitchV1? Price(CheckoutSource source, long gross, DateTimeOffset at)
    {
        if (source.Prior is not
            {
                Basis: "Paid", SwitchFundingPaise: { } funded, ActiveReductionId: null, RefundAccessEndsAt: null,
                PlanVersionId: not null, PricePaise: { } purchased, MemberAllowance: > 0
            } prior
            || !source.RosterComplete || source.Trials is { Length: > 0 }
            || prior.CalendarVersion != BillingCalendar.Version || prior.AccessPolicyVersion != GracePolicy.Version
            || prior.CancellationRevision % 2 != 0
            || source.Shops.Any(s => s.AppliedAt > at || s.CoverageEndsAt != prior.EndsAt)
            || prior.Period is not ("Month" or "Year"))
        {
            return null;
        }

        var period = prior.Period == "Month" ? BillingPeriod.Month : BillingPeriod.Year;
        var anchor = new BillingAnchor(prior.AnchorLocal, BillingCalendar.Zone, period);
        if (BillingCalendar.TryBoundary(anchor, prior.Ordinal) != prior.StartsAt
            || BillingCalendar.TryBoundary(anchor, prior.Ordinal + 1) != prior.EndsAt)
        {
            return null;
        }

        return ProrationPolicy.FundedUnusedCredit(purchased, funded, prior.StartsAt, prior.EndsAt, at) is { } credit
            ? new(purchased, credit, gross, prior.StartsAt, prior.EndsAt) : null;
    }

    internal static bool CarriesPackage(CheckoutSource source, int capacity, int members) =>
        source.Prior is { } prior && prior.Capacity <= capacity && prior.MemberAllowance <= members && source.Shops.Length <= capacity;

    internal static bool Matches(CheckoutQuoteV1 quote, CheckoutSource source) =>
        quote.PlanSwitch is { } plan && CheckoutPlanSwitchV1.MatchesQuote(quote)
        && source.PlanSwitchHash() == quote.SourceHash
        && source.Prior?.DevelopmentFixture == quote.DevelopmentFixture && source.Shops.All(s => s.TermId == quote.TermId)
        && CarriesPackage(source, quote.Capacity, quote.MembersPerShop)
        && Price(source, plan.NewPricePaise, quote.CreatedAt) == plan;
}
