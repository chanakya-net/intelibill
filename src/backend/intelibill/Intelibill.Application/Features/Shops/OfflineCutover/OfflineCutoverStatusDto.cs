namespace Intelibill.Application.Features.Shops.OfflineCutover;

public sealed record OfflineCutoverStatusDto(
    bool Draining,
    DateTimeOffset? DrainStartedAt,
    bool CanActivate,
    DateTimeOffset? EarliestActivationAt,
    int ActiveOldLeaseCount,
    int TaxProfileRevision,
    DateTimeOffset? TaxProfileActivatedAt);
