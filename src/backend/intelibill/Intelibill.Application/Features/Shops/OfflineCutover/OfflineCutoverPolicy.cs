using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Shops.OfflineCutover;

/// <summary>
/// Computes the conservative activation boundary from active offline ranges that can still issue
/// under a different seller profile. Permits expire no later than their underlying lease.
/// </summary>
public static class OfflineCutoverPolicy
{
#pragma warning disable CA1062 // An explicit null guard on activeLeases and shop would change exception behavior.
    public static OfflineCutoverStatusDto EvaluateStatus(
        Shop shop,
        IReadOnlyList<InvoiceLease> activeLeases,
        DateTimeOffset now)
    {
        var blocking = FindBlockingLeasesForStatus(shop, activeLeases, now);
        DateTimeOffset? earliest = blocking.Count > 0 ? blocking.Max(l => l.ExpiresAt) : null;
        return new OfflineCutoverStatusDto(
            Draining: shop.OfflineCutoverDrainStartedAt is not null,
            DrainStartedAt: shop.OfflineCutoverDrainStartedAt,
            CanActivate: earliest is null,
            EarliestActivationAt: earliest,
            ActiveOldLeaseCount: blocking.Count,
            TaxProfileRevision: shop.TaxProfileRevision,
            TaxProfileActivatedAt: shop.TaxProfileActivatedAt);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on activeLeases would change exception behavior.
    public static DateTimeOffset? FindEarliestActivationForTransition(
        IReadOnlyList<InvoiceLease> activeLeases,
        TaxRegime targetRegime,
        string? targetGstin,
        DateTimeOffset now)
    {
        DateTimeOffset? latestExpiry = null;
        foreach (var lease in activeLeases)
        {
            if (lease.ExpiresAt <= now)
            {
                continue;
            }

            if (MatchesTargetProfile(lease, targetRegime, targetGstin))
            {
                continue;
            }

            if (latestExpiry is null || lease.ExpiresAt > latestExpiry.Value)
            {
                latestExpiry = lease.ExpiresAt;
            }
        }

        return latestExpiry;
    }
#pragma warning restore CA1062

    private static List<InvoiceLease> FindBlockingLeasesForStatus(
        Shop shop,
        IReadOnlyList<InvoiceLease> activeLeases,
        DateTimeOffset now)
    {
        var blocking = new List<InvoiceLease>();
        foreach (var lease in activeLeases)
        {
            if (lease.ExpiresAt <= now)
            {
                continue;
            }

            if (shop.TaxRegime is TaxRegime.Regular or TaxRegime.Composition)
            {
                if (!MatchesTargetProfile(lease, shop.TaxRegime, shop.GstNumber))
                {
                    blocking.Add(lease);
                }

                continue;
            }

            // While unregistered (or undeclared), any live lease can still issue non-GST receipts.
            blocking.Add(lease);
        }

        return blocking;
    }

    private static bool MatchesTargetProfile(InvoiceLease lease, TaxRegime targetRegime, string? targetGstin) =>
        lease.SellerProfile is { } profile
        && profile.Seller.TaxRegime == targetRegime
        && string.Equals(profile.Seller.Gstin, targetGstin, StringComparison.Ordinal);
}
