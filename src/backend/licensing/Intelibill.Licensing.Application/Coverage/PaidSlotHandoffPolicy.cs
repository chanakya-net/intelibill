namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// The paid slot an early replacement hands over, read under the billing-account lock and both shops' coverage locks
/// (keys <c>'g' || least(shop)</c> then <c>'g' || greatest(shop)</c>). <c>SlotOriginShopId</c> is null when the
/// outgoing shop is not the slot's final holder under its affiliation.
/// </summary>
public sealed record PaidSlotHandoffFacts(Guid? SlotOriginShopId, DateTimeOffset? PreviousStartsAt, int SlotGeneration,
    DateTimeOffset? EffectivePaidThrough, bool IncomingHasPaidCoverage);

public static class PaidSlotHandoffPolicy
{
#pragma warning disable CA1062 // An explicit null guard on slot would change exception behavior.
    /// <summary>
    /// The outgoing shop must still hold the slot, the handoff must end where the term's effective paid-through
    /// ends, and the incoming shop may hold no other paid coverage from the cutover to the term's access end.
    /// </summary>
    public static bool Admits(PaidSlotHandoffFacts slot, DateTimeOffset originalEndsAt) =>
        slot.SlotOriginShopId is not null && slot.PreviousStartsAt is not null &&
        slot.EffectivePaidThrough == originalEndsAt && !slot.IncomingHasPaidCoverage;
#pragma warning restore CA1062
}
