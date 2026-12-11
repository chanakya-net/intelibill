namespace Intelibill.Infrastructure.Licensing;

internal sealed partial class MerchantReductionReservationStore
{

    private sealed record ObservedRow(
        Guid ShopId,
        Guid? AffiliationId,
        int ActiveMembers,
        string SeatHash,
        bool HasPendingAffiliation);

    private sealed record ManifestPrior(Guid EventId, string Digest);

    private sealed record ManifestShopRow(
        Guid ShopId,
        Guid AffiliationRequestId,
        bool Retained,
        int ExpectedActiveMembers,
        string ExpectedSeatHash);

    private sealed record FenceShopRow(
        Guid ShopId,
        Guid AffiliationId,
        string State,
        DateTimeOffset StartsAt,
        DateTimeOffset AccessEndsAt,
        int Capacity,
        int Members,
        int ActiveMembers,
        string SeatHash,
        string? SuspensionMode,
        bool Closed,
        string AccountRestriction);

    private sealed record PriorReceipt(
        Guid EventId,
        string Digest,
        string? FenceHash,
        string Outcome,
        byte[] Command);
}
