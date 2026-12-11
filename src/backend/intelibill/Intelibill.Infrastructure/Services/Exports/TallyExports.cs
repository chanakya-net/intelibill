using Intelibill.Shared.Web.Persistence;
using System.Data;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Storage;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Infrastructure.Services.Exports.Streaming;
using BusinessTimeZones = Intelibill.Domain.Common.BusinessTimeZones;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed class TallyExports(
    ApplicationDbContext db,
    ITallyProfileStore profiles,
    TallyExportTracking tracking,
    TallyExportSnapshotSource source,
    TallyExportCatalog catalog,
    TallyExportXml xml,
    ITallyOpeningBalancesExport openingBalances,
    ITenantFileStore fileStore,
    TimeProvider clock) : ITallyExports
{

#pragma warning disable CA1062 // An explicit null guard on request would change exception behavior.
    public async Task<ErrorOr<TallyExportFile>> ExportAsync(TallyExportRequest request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        string? writtenStorageKey = null;
        try
        {
            ShopTallySettings? settings;
            if (request.BatchId is null)
            {
                await db.SetReadOnlyAsync(ct);
                settings = await db.ShopTallySettings
                    .AsNoTracking()
                    .SingleOrDefaultAsync(row => row.ShopId == request.ShopId, ct);
            }
            else
            {
                // Shop setup locks the shop before updating the profile and ledger mappings.
                if (await tracking.LockShopForExportAsync(request.ShopId, ct) == Guid.Empty)
                {
                    return Errors.Shop.ShopNotFound;
                }

                settings = await tracking.LockProfileAsync(request.ShopId, ct);
            }

            if (!TallyProfileRules.IsName(settings?.CompanyName)
                    || settings is null)
            {
                return Errors.TallyExport.ProfileMissing;
            }

            var loaded = await RenderAsync(request, settings, now, transaction, ct);
            if (loaded.IsError)
            {
                return loaded.Errors;
            }

            if (request.BatchId is { } batchId)
            {
                var rendered = loaded.Value;
                writtenStorageKey = TenantFileKeys.TallyBatch(request.ShopId, batchId);
                await PersistBatchArchiveAsync(request.ShopId, writtenStorageKey, rendered.Result.File.Content, ct);
                StageTrackedBatch(request, rendered, settings, batchId, writtenStorageKey, now);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                writtenStorageKey = null;
            }

            return loaded.Value.Result.File;
        }
        catch (Exception exception)
        {
            await DeleteBatchArchiveBestEffortAsync(request.ShopId, writtenStorageKey);
            if (request.BatchId is not null
                    && IsConcurrent(exception))
            {
                return Errors.TallyExport.ConcurrentExport;
            }

            throw;
        }
    }
#pragma warning restore CA1062

    public async Task<ErrorOr<TallyExportHistory>> HistoryAsync(Guid shopId, string? cursor, int pageSize, CancellationToken ct)
    {
        var position = cursor is null ? null : TallyHistoryCursor.Parse(cursor);
        if (cursor is not null && position is null)
        {
            return Errors.TallyExport.SelectionInvalid;
        }

        return await tracking.ReadHistoryAsync(shopId, position, pageSize, clock.GetUtcNow(), ct);
    }

    public async Task<ErrorOr<TallyExportFile>> FileAsync(Guid shopId, Guid batchId, CancellationToken ct)
    {
        var batch = await tracking.ReadBatchAsync(shopId, batchId, ct);
        if (batch is null)
        {
            return Errors.TallyExport.BatchNotFound;
        }

        if (batch.RequestedAt < clock.GetUtcNow().AddDays(-TallyExportTracking.RetentionDays))
        {
            return Errors.TallyExport.BatchContentExpired;
        }

        byte[] content;
        if (!string.IsNullOrWhiteSpace(batch.StorageKey))
        {
            await using var stored = await fileStore.OpenReadAsync(shopId, batch.StorageKey, ct);
            if (stored is null)
            {
                return Errors.TallyExport.BatchContentExpired;
            }

            content = await TallyExportTracking.DecompressAsync(stored.Content, ct);
        }
        else if (batch.Content is not null)
        {
            content = TallyExportTracking.Decompress(batch.Content);
        }
        else
        {
            return Errors.TallyExport.BatchContentExpired;
        }

        return new TallyExportFile(content, batch.ContentType, batch.FileName,
            batch.MasterCount, batch.VoucherCount, batch.AlterCount, batch.CancelCount, batch.Id);
    }

    private async Task<ErrorOr<TallyLoadedExport>> RenderAsync(
        TallyExportRequest request,
        ShopTallySettings settings,
        DateTimeOffset now,
        IDbContextTransaction transaction,
        CancellationToken ct)
    {
        var shop = await db.Shops.AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.ShopId, ct);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var mappings = await profiles.GetMappingsAsync(shop.Id, ct);
        var profile = TallyProfileProjection.Project(settings, mappings);
        var frozen = await tracking.ReadPartyNamesAsync(shop.Id, (int)ExportReadLimits.SourceRows - mappings.Count, ct);
        var masterBudget = (int)ExportReadLimits.SourceRows - mappings.Count - frozen.Count;
        if (masterBudget < 0)
        {
            return Errors.Export.ReadLimitExceeded(ExportReadLimits.SourceRows, mappings.Count + frozen.Count, "tally", "xml");
        }

        var ledgers = new TallyLedgerResolver(profile, frozen, request.Scope);
        var parties = await catalog.SeedPartiesAsync(shop.Id, ledgers, masterBudget, ct);
        if (parties.IsError)
        {
            return parties.Errors;
        }

        masterBudget -= parties.Value;
        if (request.Scope == TallyExportScope.OpeningBalances)
        {
            return await OpeningAsync(request, shop, (profile, ledgers), now, masterBudget, ct);
        }

        var render = new TallyRenderRequest(shop.Id, request.From, request.To, request.Scope, request.Mode, now, request.BatchId);
        var prepared = await source.LoadAsync(render, shop, profile, ledgers, transaction, masterBudget, ct);
        if (prepared.IsError)
        {
            return prepared.Errors;
        }

        var result = await xml.RenderAsync(render, prepared.Value, ct);
        return result.IsError ? result.Errors : new TallyLoadedExport(ledgers, result.Value);
    }

    private async Task<ErrorOr<TallyLoadedExport>> OpeningAsync(
        TallyExportRequest request,
        Shop shop,
        (TallyProfileDto Profile, TallyLedgerResolver Ledgers) configuration,
        DateTimeOffset now,
        int remainingRows,
        CancellationToken ct)
    {
        var (profile, ledgers) = configuration;
        var zone = BusinessTimeZones.Resolve(shop.BusinessTimeZoneId);
        if (request.To > DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime))
        {
            return Errors.TallyExport.SelectionInvalid;
        }

        var includesStock = profile.InvoiceMode == TallyProfileRules.ItemInvoice;
        var loaded = await openingBalances.LoadAsync(shop.Id, request.To, zone, includesStock, remainingRows, ct);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var document = TallyOpeningBalanceXmlWriter.ToXml(loaded.Value, ledgers);
        if (ledgers.Errors.Count > 0)
        {
            return ledgers.Errors.ToList();
        }

        var count = document.Descendants("TALLYMESSAGE").Count();
        var rows = count + document.Descendants()
            .LongCount(element => element.Name.LocalName is "BILLALLOCATIONS.LIST" or "BATCHALLOCATIONS.LIST");
        if (rows > ExportReadLimits.FileRows)
        {
            return Errors.Export.RowLimitExceeded(ExportReadLimits.FileRows, rows, "tally", "xml");
        }

        var content = TallyEnvelopeWriter.ToUtf8Bytes(document);
        var file = new TallyExportFile(content, "application/xml",
            FormattableString.Invariant($"tally-opening-balances-{request.To:yyyy-MM-dd}.xml"), count, 0, 0, 0, request.BatchId);
        return new TallyLoadedExport(ledgers, new TallyRenderResult(file, []));
    }

    private async Task PersistBatchArchiveAsync(
        Guid shopId,
        string storageKey,
        byte[] rawContent,
        CancellationToken ct)
    {
        var compressed = TallyExportTracking.Compress(rawContent);
        await using var stream = new MemoryStream(compressed, writable: false);
        using var budget = TallyStreamingHelpers.StartArchiveUploadBudget(ct);
        await fileStore.WriteAsync(shopId, storageKey, stream, "application/gzip", budget.Token);
    }

    private async Task DeleteBatchArchiveBestEffortAsync(Guid shopId, string? storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
        {
            return;
        }

        try
        {
            await fileStore.DeleteAsync(shopId, storageKey, CancellationToken.None);
        }
#pragma warning disable CA1031 // Preserve export failure handling for all provider exceptions.
        catch
#pragma warning restore CA1031
        {
            // Best-effort orphan cleanup; lifecycle policy also removes expired blobs.
        }
    }

    private void StageTrackedBatch(
        TallyExportRequest request,
        TallyLoadedExport rendered,
        ShopTallySettings settings,
        Guid batchId,
        string storageKey,
        DateTimeOffset now)
    {
        var batch = BuildBatch(request, rendered, batchId, storageKey, now);
        tracking.Add(batch, rendered.Result.Items, rendered.Ledgers.NewParties);
        settings.RecordExport();
    }

    private static TallyExportBatch BuildBatch(
        TallyExportRequest request,
        TallyLoadedExport rendered,
        Guid id,
        string storageKey,
        DateTimeOffset now)
    {
        var file = rendered.Result.File;
        var batch = new TallyExportBatch
        {
            Id = id,
            ShopId = request.ShopId,
            CompanyKey = TallyExportXml.CompanyKey(rendered.Ledgers),
            Scope = request.Scope.ToString(),
            Mode = request.Mode.ToString(),
            From = request.From,
            To = request.To,
            RequestedBy = request.Actor,
            RequestedAt = now,
            MasterCount = file.MasterCount,
            VoucherCount = file.VoucherCount,
            AlterCount = file.AlterCount,
            CancelCount = file.CancelCount,
            ContentSha256 = TallyExportTracking.Hash(file.Content),
            FileName = file.FileName,
            ContentType = file.ContentType,
        };
        batch.StoreInFileStore(storageKey);
        return batch;
    }

    private static bool IsConcurrent(Exception exception) =>
        exception is DbUpdateConcurrencyException
        || (exception is DbUpdateException ? exception.InnerException : exception) is PostgresException
        {
            SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.LockNotAvailable,
        };
}

internal sealed record TallyLoadedExport(TallyLedgerResolver Ledgers, TallyRenderResult Result);
