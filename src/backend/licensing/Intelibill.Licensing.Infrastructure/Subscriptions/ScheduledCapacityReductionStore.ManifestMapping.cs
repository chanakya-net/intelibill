using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Infrastructure.Subscriptions;

internal sealed partial class ScheduledCapacityReductionStore
{

    private static ReductionManifestPageV1 CreateManifestPage(
        Guid eventId,
        ScheduledCapacityReductionV1 s,
        Guid orderId,
        Guid routingShop,
        long generation,
        int i,
        int pageCount,
        int sourceShopCount,
        int retainedShopCount,
        string sourceDigest,
        string retainedDigest,
        DateTimeOffset expiresAt,
        ReductionManifestShopV1[] slice) =>
        new ReductionManifestPageV1(
            1,
            eventId,
            s.ScheduleId,
            orderId,
            s.AccountId,
            s.TermId,
            routingShop,
            generation,
            i,
            pageCount,
            sourceShopCount,
            retainedShopCount,
            sourceDigest,
            retainedDigest,
            expiresAt,
            slice);

    private static ReductionReservationV1 CreateReservation(
        Guid reserveId,
        ScheduledCapacityReductionV1 s,
        Guid orderId,
        Guid routingShop,
        long generation,
        int pageCount,
        int sourceShopCount,
        int retainedShopCount,
        string sourceDigest,
        string retainedDigest,
        DateTimeOffset expiresAt,
        long expectedSourceRevision,
        Guid successorTermId) =>
        new ReductionReservationV1(
            1,
            reserveId,
            ReductionTransportV1.ReserveKind,
            s.ScheduleId,
            orderId,
            s.AccountId,
            s.TermId,
            routingShop,
            generation,
            pageCount,
            sourceShopCount,
            retainedShopCount,
            sourceDigest,
            retainedDigest,
            s.SourceHash,
            s.PriorCapacity,
            s.PriorMemberAllowance,
            s.TargetCapacity,
            s.TargetMemberAllowance,
            s.CurrentStartsAt,
            s.CurrentPaidThrough,
            s.RenewalEndsAt,
            expiresAt,
            expectedSourceRevision,
            successorTermId,
            s.SuspensionDisclosed,
            null);
}
