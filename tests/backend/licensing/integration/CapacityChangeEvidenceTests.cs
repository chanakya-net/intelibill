using Intelibill.Licensing.Application.Changes;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// The rules a capacity quote, reduction preview, scheduled reduction and cancellation change must meet before they are
/// written, and the scheduled reduction lifecycle, without a database. They replace the former database
/// triggers; the ScheduledCancellation/16 and CapacityIncreaseQuote..03 tests prove the writers end to end.
/// </summary>
public sealed class CapacityChangeEvidenceTests
{
    private static readonly DateTimeOffset Starts = CapacityIncreaseQuoteTests.January31;
    private static readonly DateTimeOffset Ends = CapacityIncreaseQuoteTests.February29;
    private static readonly DateTimeOffset Now = CapacityIncreaseQuoteTests.February14;
    private static readonly Guid Account = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid Term = Guid.Parse("30000000-0000-4000-8000-000000000001");
    private static readonly CapacityChangeSourceShop ShopA = new(Guid.Parse("20000000-0000-4000-8000-000000000001"), "A",
        Guid.Parse("21000000-0000-4000-8000-000000000001"));
    private static readonly CapacityChangeSourceShop ShopB = new(Guid.Parse("20000000-0000-4000-8000-000000000002"), "B",
        Guid.Parse("21000000-0000-4000-8000-000000000002"));
    private static readonly string Hash = new('a', 64);

    [Fact]
    public void QuoteNamesItsShopsAndFreezesTheCurrentPaidInterval()
    {
        var source = Source();
        var quote = Quote(source);

        Assert.True(CapacityChangeQuoteEvidence.IsComplete(quote, source));
        Assert.False(CapacityChangeQuoteEvidence.IsComplete(quote with { ShopCount = 1 }, source));
        Assert.False(CapacityChangeQuoteEvidence.IsComplete(quote with { ShopHash = Shops(ShopA) }, source));
        Assert.False(CapacityChangeQuoteEvidence.IsComplete(quote, source with { Shops = [ShopA, ShopA] }));
        Assert.False(CapacityChangeQuoteEvidence.IsComplete(quote with { Currency = "USD" }, source));
        Assert.False(CapacityChangeQuoteEvidence.IsComplete(quote with { PriorCapacity = 2 }, source));
        Assert.False(CapacityChangeQuoteEvidence.IsComplete(quote with { IntervalStartsAt = Now }, source));
        Assert.False(CapacityChangeQuoteEvidence.IsComplete(quote with { PaidThrough = Now }, source));
        Assert.False(CapacityChangeQuoteEvidence.IsComplete(quote, source with { Superseded = true }));
    }

    [Fact]
    public void PreviewNamesItsShopsOnAnUnsupersededPaidTerm()
    {
        var source = Source();
        var preview = Preview(source);

        Assert.True(CapacityReductionEvidence.PreviewIsComplete(preview, source));
        Assert.False(CapacityReductionEvidence.PreviewIsComplete(preview with { SourceShopCount = 1 }, source));
        Assert.False(CapacityReductionEvidence.PreviewIsComplete(preview, source with { Basis = "Trial" }));
        Assert.False(CapacityReductionEvidence.PreviewIsComplete(preview, source with { Superseded = true }));
        Assert.False(CapacityReductionEvidence.PreviewIsComplete(preview with { PriorCapacity = 2 }, source));
        Assert.False(CapacityReductionEvidence.PreviewIsComplete(preview with { CurrentPaidThrough = Now }, source));
    }

    [Fact]
    public void ScheduleRetainsFittingSourceShopsAndCarriesItsPreview()
    {
        var source = Source();
        var preview = Preview(source);
        var schedule = Schedule(preview, [ShopA.ShopId]);
        var observed = Observed(1, 2);

        Assert.True(Complete(schedule, preview, [ShopA.ShopId], observed));
        Assert.False(Complete(schedule with { State = ScheduledReductionLifecycle.Funded }, preview, [ShopA.ShopId], observed));
        Assert.False(Complete(schedule, preview, [ShopA.ShopId, ShopB.ShopId], observed));
        Assert.False(Complete(schedule with { RetainedShopHash = Shops(ShopB) }, preview, [ShopA.ShopId], observed));
        Assert.False(Complete(schedule, preview, [ShopA.ShopId], Observed(0, 2)));
        Assert.False(Complete(schedule, preview, [ShopA.ShopId], Observed(4, 2)));
        var stranger = Guid.NewGuid();
        Assert.False(Complete(schedule with { RetainedShopHash = CheckoutOrdersV1.ShopHash([stranger]) }, preview, [stranger],
            new Dictionary<Guid, ReductionObservedShopV1> { [stranger] = new(stranger, Guid.NewGuid(), 1, Hash, true) }));
    }

    [Fact]
    public void ScheduleMustMatchItsUnexpiredPreview()
    {
        var preview = Preview(Source());
        var schedule = Schedule(preview, [ShopA.ShopId]);
        var observed = Observed(1, 2);

        Assert.False(Complete(schedule with { AmountPaise = 1 }, preview, [ShopA.ShopId], observed));
        Assert.False(Complete(schedule with { TargetCapacity = 2 }, preview, [ShopA.ShopId], observed));
        Assert.False(Complete(schedule with { TargetMode = "Grouped" }, preview, [ShopA.ShopId], observed));
        Assert.False(Complete(schedule with { SourceHash = new string('b', 64) }, preview, [ShopA.ShopId], observed));
        Assert.False(Complete(schedule with { EffectiveAt = Now }, preview, [ShopA.ShopId], observed));
        Assert.False(Complete(schedule with { CreatedAt = preview.CreatedAt.AddTicks(-10) }, preview, [ShopA.ShopId], observed));
        Assert.False(Complete(schedule with { CreatedAt = preview.ExpiresAt }, preview, [ShopA.ShopId], observed));
    }

    [Fact]
    public void ReductionLifecycleMovesOnlyForward()
    {
        Assert.True(ScheduledReductionLifecycle.CanMove(ScheduledReductionLifecycle.Scheduled, ScheduledReductionLifecycle.Funded));
        Assert.True(ScheduledReductionLifecycle.CanMove(ScheduledReductionLifecycle.NeedsResolution,
            ScheduledReductionLifecycle.Applying));
        Assert.True(ScheduledReductionLifecycle.CanMove(ScheduledReductionLifecycle.Applying, ScheduledReductionLifecycle.Applied));
        Assert.False(ScheduledReductionLifecycle.CanMove(ScheduledReductionLifecycle.Scheduled,
            ScheduledReductionLifecycle.Applying));
        Assert.False(ScheduledReductionLifecycle.CanMove(ScheduledReductionLifecycle.Funded, ScheduledReductionLifecycle.Scheduled));
        foreach (var final in new[] { ScheduledReductionLifecycle.Applied, ScheduledReductionLifecycle.NeedsReview })
        {
            Assert.Throws<InvalidOperationException>(() =>
                ScheduledReductionLifecycle.From(final, ScheduledReductionLifecycle.Applying));
        }
    }

    [Fact]
    public void CancellationNeedsTheUnrenewedPaidBoundary()
    {
        var term = new TermFactsRow(Term, Account, "Grouped", 3, Starts, Ends, "Paid", "Month", null, null, 1, 3, 12000L,
            "INR", null, null, false, null, null);

        Assert.True(SubscriptionCancellationEvidence.FitsPaidBoundary(term, false, Ends, Now, 3));
        Assert.False(SubscriptionCancellationEvidence.FitsPaidBoundary(term, true, Ends, Now, 3));
        Assert.False(SubscriptionCancellationEvidence.FitsPaidBoundary(term with { Basis = "Trial" }, false, Ends, Now, 3));
        Assert.False(SubscriptionCancellationEvidence.FitsPaidBoundary(term with { PricePaise = null }, false, Ends, Now, 3));
        Assert.False(SubscriptionCancellationEvidence.FitsPaidBoundary(term, false, Ends, Starts.AddTicks(-10), 3));
        Assert.False(SubscriptionCancellationEvidence.FitsPaidBoundary(term, false, Ends.AddDays(1), Now, 3));
        Assert.False(SubscriptionCancellationEvidence.FitsPaidBoundary(term, false, Ends, Now, 4));
    }

    private static bool Complete(ScheduledCapacityReductionV1 schedule, CapacityReductionPreviewV1 preview, Guid[] retained,
        IReadOnlyDictionary<Guid, ReductionObservedShopV1> observed) =>
        CapacityReductionEvidence.ScheduleIsComplete(schedule, preview, [ShopA, ShopB], retained, observed);

    private static Dictionary<Guid, ReductionObservedShopV1> Observed(int a, int b) => new()
    {
        [ShopA.ShopId] = new(ShopA.ShopId, ShopA.RequestId, a, Hash, true),
        [ShopB.ShopId] = new(ShopB.ShopId, ShopB.RequestId, b, Hash, true),
    };

    private static string Shops(params CapacityChangeSourceShop[] shops) => CheckoutOrdersV1.ShopHash(shops.Select(s => s.ShopId));

    private static CapacityChangeSource Source() => new(Term, Starts, Ends, 3, "Paid", "Month", null, 1, null, 3, 12000L, "INR",
        Guid.NewGuid(), false, false, false, 0, false, false, [ShopA, ShopB], true, null);

    private static CapacityChangeQuoteV1 Quote(CapacityChangeSource s) => new(Account, Guid.NewGuid(), Term, "Payable", null, [],
        s.PlanVersionId, Guid.NewGuid(), Guid.NewGuid(), 2, "Grow", "Month", s.Capacity, 4, 3, 3, s.Shops.Length,
        Shops(s.Shops), s.Hash(), 12000L, 16000L, 4000L, 2000L, "INR", "TaxInclusiveFinal", s.StartsAt, s.EndsAt, Now, 1L, 1L,
        null, 1, "Asia/Kolkata", "proration/1", "calendar/1", false, Now, Now.AddMinutes(15), Now.AddMinutes(15), false, Hash);

    private static CapacityReductionPreviewV1 Preview(CapacityChangeSource s) => new(Account, Guid.NewGuid(), Term,
        s.PlanVersionId, Guid.NewGuid(), Guid.NewGuid(), 2, "Solo", "Month", s.Capacity, 1, 3, 3, "Independent", 2, 1, 1,
        s.Shops.Length, Shops(s.Shops), s.Hash(), Hash, false, 0, 6000L, "INR", "TaxInclusiveFinal", "terms/1", "refunds/1",
        "Asia/Kolkata", "calendar/1", "renewal/1", "2028-01-31T10:00:00", 1, s.StartsAt, s.EndsAt, s.EndsAt,
        s.EndsAt.AddMonths(1), false, Now, Now.AddMinutes(15), false, Hash);

    private static ScheduledCapacityReductionV1 Schedule(CapacityReductionPreviewV1 p, Guid[] retained) => new(Account,
        Guid.NewGuid(), p.PreviewId, p.TermId, ScheduledReductionLifecycle.Scheduled, null, p.TargetPlanId, p.TargetPlanVersionId,
        p.TargetPlanVersion, p.TargetPlanName, p.Period, p.PriorCapacity, p.TargetCapacity, p.PriorMemberAllowance,
        p.TargetMemberAllowance, p.TargetMode, p.SourceShopCount, p.SourceShopHash, retained.Length,
        CheckoutOrdersV1.ShopHash(retained), p.SourceHash, Hash, p.AmountPaise, p.Currency, p.PriceBasis,
        p.CustomerTermsVersion, p.RefundPolicyVersion, p.BillingTimeZone, p.CalendarVersion, p.RenewalPolicyVersion,
        p.AnchorLocal, p.Ordinal, p.CurrentStartsAt, p.CurrentPaidThrough, p.RenewalStartsAt, p.RenewalEndsAt, 0, null, null,
        p.SuspensionDisclosed, p.DevelopmentFixture, Now.AddMinutes(1), null, null, Hash);
}
