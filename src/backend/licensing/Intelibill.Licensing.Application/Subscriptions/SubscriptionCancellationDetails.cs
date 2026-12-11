using System.Security.Cryptography;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>
/// A term's cancellation detail and the paid source a cancellation is scheduled from, read with the status clock. The
/// merchant read, the schedule and the provider's saved-only read share them, so all three see one source and hash.
/// </summary>
public sealed class SubscriptionCancellationDetails(IScheduledSubscriptionChangeStore store, TimeProvider clock)
{
    public async Task<ErrorOr<SubscriptionCancellationDetailV1>> ReadDetailAsync(Guid account, Guid term, Guid? after,
        bool commercial, bool savedOnly, CancellationToken ct)
    {
        var row = await store.ReadTermAsync(account, term, ct);
        if (row is null)
        {
            return Errors.Billing.CancellationNotFound;
        }

        if (SubscriptionStatusProjection.ActiveCancellation(row) is { } saved
            && SubscriptionStatusProjection.ToFacts(row).Evidence == TermEvidenceState.Complete)
        {
            var frozen = await store.ReadFrozenShopsAsync(account, saved.ChangeId, after, ct);
            return Detail(row, saved.Version, saved.ChangeId, commercial, null, (saved.ShopHash, saved.ShopCount, frozen));
        }

        if (savedOnly)
        {
            return Errors.Billing.CancellationNotFound;
        }

        var source = await ReadSourceAsync(row, SubscriptionStatusProjection.EvaluationInstant(clock), ct);
        if (source is null)
        {
            return Errors.Billing.CancellationConflict;
        }

        var page = source.Shops.Where(shop => after is null || shop.ShopId.CompareTo(after.Value) > 0)
            .Take(SubscriptionCancellationsV1.PageSize + 1).Select(shop => new CancellationShopV1(shop.ShopId, shop.ShopName))
            .ToArray();
        return Detail(
            row,
            row.Cancellation?.Version ?? 0,
            null,
            commercial,
            source.SourceHash,
            (source.ShopHash, source.Shops.Length, page));
    }

#pragma warning disable CA1062 // An explicit null guard on row would change exception behavior.
    public async Task<CancellationSource?> ReadSourceAsync(TermFactsRow row, DateTimeOffset at, CancellationToken ct)
    {
        var facts = SubscriptionStatusProjection.ToFacts(row);
        if (row.RefundBoundary is not null || SubscriptionStatusProjection.ActiveCancellation(row) is not null
            || facts is not { Evidence: TermEvidenceState.Complete, Basis: SubscriptionBasis.Paid }
            || row.PricePaise is not >= 0 || row.Currency != "INR" || at < row.StartsAt || at >= row.EndsAt)
        {
            return null;
        }

        var shops = await store.ReadAssignedShopsAsync(row.AccountId, row.TermId, ct);
        if (shops.Length == 0 || shops.Length > row.Capacity
            || shops.Any(shop => shop.AppliedAt > at || shop.CoverageEndsAt != row.EndsAt
                || shop.ShopName.Length > SubscriptionCancellationsV1.MaximumShopNameLength || string.IsNullOrWhiteSpace(shop.ShopName)))
        {
            return null;
        }

        var shopHash = Hash(shops);
        return new(row, shops, shopHash, Hash(new { Term = row, Shops = shopHash, SubscriptionCancellationsV1.Policy }));
    }
#pragma warning restore CA1062

    private static SubscriptionCancellationDetailV1 Detail(
        TermFactsRow row,
        long version,
        Guid? change,
        bool commercial,
        string? sourceHash,
        (string ShopHash, int Count, CancellationShopV1[] Rows) shops)
    {
        var (shopHash, count, rows) = shops;
        var page = rows.Take(SubscriptionCancellationsV1.PageSize).ToArray();
        return new(1, row.AccountId, row.TermId, version, change, row.EndsAt, SubscriptionCancellationsV1.Policy,
            "Asia/Kolkata", "Paid", commercial ? new(row.PricePaise, row.Currency, row.PlanVersionId) : null,
            sourceHash, shopHash, count, page, rows.Length > page.Length ? page[^1].ShopId : null, NoRefund: true, NoGrace: true);
    }

    internal static string Hash<T>(T value) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
