using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed class TallyExportTracking(ApplicationDbContext db)
{
    internal const int RetentionDays = 90;

    // Raw SQL reason: The export fence uses PostgreSQL FOR KEY SHARE NOWAIT, preserving the weakest lock and immediate refusal.
    internal Task<Guid> LockShopForExportAsync(Guid shopId, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM public.shops WHERE id = {shopId} FOR KEY SHARE NOWAIT")
            .SingleOrDefaultAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    internal Task<ShopTallySettings?> LockProfileAsync(Guid shopId, CancellationToken ct) =>
        db.ShopTallySettings.FromSql(
            $"SELECT * FROM public.shop_tally_settings WHERE shop_id = {shopId} FOR UPDATE NOWAIT").SingleOrDefaultAsync(ct);

    internal async Task<IReadOnlyList<TallyPartyName>> ReadPartyNamesAsync(Guid shopId, int maxRows, CancellationToken ct) =>
        await db.Set<TallyPartyLedger>().AsNoTracking()
            .Where(party => party.ShopId == shopId)
            .OrderBy(party => party.PartyKind).ThenBy(party => party.PartyId)
            .Take(maxRows + 1)
            .Select(party => new TallyPartyName(party.PartyKind, party.PartyId, party.LedgerName))
            .ToListAsync(ct);

    internal async Task<List<TallyExportItem>> LatestAsync(
        Guid shopId,
        string company,
        string kind,
        IReadOnlyCollection<string> ids,
        CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var items = db.Set<TallyExportItem>().AsNoTracking();
        var batches = db.Set<TallyExportBatch>().AsNoTracking();
        var query =
            from item in items
            join batch in batches on item.BatchId equals batch.Id
            where item.ShopId == shopId && batch.ShopId == shopId && batch.CompanyKey == company
                && item.RecordKind == kind && ids.Contains(item.RemoteId)
            group new { Item = item, batch.Sequence } by item.RemoteId into history
            select history.OrderByDescending(entry => entry.Sequence).First().Item;
        return await query.ToListAsync(ct);
    }

    internal Task<List<string>> ReadStockOnlyIdsAsync(TallyRenderRequest request, string company, int limit, CancellationToken ct)
    {
        var items = db.Set<TallyExportItem>().AsNoTracking();
        var batches = db.Set<TallyExportBatch>().AsNoTracking();
        return (from item in items
                join batch in batches on item.BatchId equals batch.Id
                where item.ShopId == request.ShopId && batch.ShopId == request.ShopId && batch.CompanyKey == company
                    && item.IsStockOnly && item.VoucherDate >= request.From && item.VoucherDate <= request.To
                select item.RemoteId)
            .Distinct()
            .OrderBy(id => id)
            .Take(limit + 1)
            .ToListAsync(ct);
    }

    internal async Task<TallyExportHistory> ReadHistoryAsync(
        Guid shopId,
        TallyHistoryCursor? cursor,
        int pageSize,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var cutoff = now.AddDays(-RetentionDays);
        var query = db.Set<TallyExportBatch>().AsNoTracking().Where(batch => batch.ShopId == shopId);
        if (cursor is { } position)
        {
            query = query.Where(batch => batch.RequestedAt < position.At
                || (batch.RequestedAt == position.At && batch.Id.CompareTo(position.Id) < 0));
        }

        var page = await query.OrderByDescending(batch => batch.RequestedAt).ThenByDescending(batch => batch.Id)
            .Take(pageSize + 1)
            .Select(batch => new TallyExportHistoryItem(
                batch.Id, batch.Scope, batch.Mode, batch.From, batch.To, batch.RequestedAt,
                batch.MasterCount, batch.VoucherCount, batch.AlterCount, batch.CancelCount, batch.FileName,
                batch.RequestedAt >= cutoff && (batch.StorageKey != null || batch.Content != null)))
            .ToListAsync(ct);

        var hasNext = page.Count > pageSize;
        var items = page.Take(pageSize).ToList();
        return new TallyExportHistory(items, hasNext ? TallyHistoryCursor.Encode(items[^1]) : null);
    }

    internal Task<TallyExportBatch?> ReadBatchAsync(Guid shopId, Guid id, CancellationToken ct) =>
        db.Set<TallyExportBatch>().AsNoTracking().SingleOrDefaultAsync(batch => batch.ShopId == shopId && batch.Id == id, ct);

    internal Task<List<ExpiredTallyBatchFile>> ReadExpiredFilesAsync(
        Guid shopId,
        DateTimeOffset now,
        int limit,
        CancellationToken ct)
    {
        var cutoff = now.AddDays(-RetentionDays);
        return db.Set<TallyExportBatch>().AsNoTracking()
            .Where(batch =>
                batch.ShopId == shopId
                && batch.RequestedAt < cutoff
                && (batch.StorageKey != null || batch.Content != null))
            .OrderBy(batch => batch.RequestedAt)
            .ThenBy(batch => batch.Id)
            .Take(limit)
            .Select(batch => new ExpiredTallyBatchFile(batch.Id, batch.StorageKey))
            .ToListAsync(ct);
    }

    internal Task ClearExpiredFilesAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> batchIds,
        CancellationToken ct) =>
        db.Set<TallyExportBatch>()
            .Where(batch => batch.ShopId == shopId && batchIds.Contains(batch.Id))
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(batch => batch.StorageKey, (string?)null)
                    .SetProperty(batch => batch.Content, (byte[]?)null),
                ct);

    internal void Add(
        TallyExportBatch batch,
        IReadOnlyCollection<TallyExportItem> items,
        IReadOnlyList<TallyPartyName> parties)
    {
        db.Add(batch);
        db.AddRange(items);
        db.AddRange(parties.Select(party => new TallyPartyLedger
        {
            ShopId = batch.ShopId,
            PartyKind = party.Kind,
            PartyId = party.PartyId,
            LedgerName = party.LedgerName,
            LedgerNameKey = party.LedgerName.ToUpperInvariant(),
            FirstExportedBatchId = batch.Id,
        }));
    }

    internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    internal static byte[] Compress(byte[] bytes)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(bytes);
        }
        return output.ToArray();
    }

    internal static byte[] Decompress(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        using var result = new MemoryStream();
        gzip.CopyTo(result);
        return result.ToArray();
    }

    internal static async Task<byte[]> DecompressAsync(Stream compressed, CancellationToken ct)
    {
        await using var gzip = new GZipStream(compressed, CompressionMode.Decompress, leaveOpen: true);
        using var result = new MemoryStream();
        await gzip.CopyToAsync(result, ct);
        return result.ToArray();
    }
}

internal sealed record ExpiredTallyBatchFile(Guid Id, string? StorageKey);

internal sealed record TallyHistoryCursor(DateTimeOffset At, Guid Id)
{
    internal static string Encode(TallyExportHistoryItem item) =>
        string.Create(CultureInfo.InvariantCulture, $"{item.RequestedAt.UtcTicks}.{item.Id:N}");

    internal static TallyHistoryCursor? Parse(string cursor)
    {
        var parts = cursor.Split('.');
        return parts.Length == 2 && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            && ticks >= DateTimeOffset.MinValue.Ticks && ticks <= DateTimeOffset.MaxValue.Ticks
            && Guid.TryParseExact(parts[1], "N", out var id)
            ? new TallyHistoryCursor(new DateTimeOffset(ticks, TimeSpan.Zero), id)
            : null;
    }
}
