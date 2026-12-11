using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Infrastructure.Subscriptions;

internal sealed partial class ScheduledCapacityReductionStore
{
    private readonly record struct ReductionManifest(
        Guid OrderId,
        Guid RoutingShop,
        long Generation,
        int PageCount,
        int SourceShopCount,
        int RetainedShopCount,
        string SourceDigest,
        string RetainedDigest,
        DateTimeOffset ExpiresAt);

    private static ReductionManifestPageV1 CreateManifestPage(
        Guid eventId,
        ScheduledCapacityReductionV1 s,
        ReductionManifest manifest,
        int i,
        ReductionManifestShopV1[] slice) =>
        new ReductionManifestPageV1(
            1,
            eventId,
            s.ScheduleId,
            manifest.OrderId,
            s.AccountId,
            s.TermId,
            manifest.RoutingShop,
            manifest.Generation,
            i,
            manifest.PageCount,
            manifest.SourceShopCount,
            manifest.RetainedShopCount,
            manifest.SourceDigest,
            manifest.RetainedDigest,
            manifest.ExpiresAt,
            slice);

    private static ReductionReservationV1 CreateReservation(
        Guid reserveId,
        ScheduledCapacityReductionV1 s,
        ReductionManifest manifest,
        long expectedSourceRevision,
        Guid successorTermId) =>
        new ReductionReservationV1(
            1,
            reserveId,
            ReductionTransportV1.ReserveKind,
            s.ScheduleId,
            manifest.OrderId,
            s.AccountId,
            s.TermId,
            manifest.RoutingShop,
            manifest.Generation,
            manifest.PageCount,
            manifest.SourceShopCount,
            manifest.RetainedShopCount,
            manifest.SourceDigest,
            manifest.RetainedDigest,
            s.SourceHash,
            s.PriorCapacity,
            s.PriorMemberAllowance,
            s.TargetCapacity,
            s.TargetMemberAllowance,
            s.CurrentStartsAt,
            s.CurrentPaidThrough,
            s.RenewalEndsAt,
            manifest.ExpiresAt,
            expectedSourceRevision,
            successorTermId,
            s.SuspensionDisclosed,
            null);
}
