using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Shops.GstCataloguePreparation;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.GstCataloguePreparation;

internal sealed partial class GstCatalogueScanRunner(
    ApplicationDbContext db,
    IWorkerSessionScope workerSessionScope,
    ITenantWriteScope tenantScope,
    IGstCataloguePreparationRepository repository,
    GstCatalogueLookupClient lookupClient,
    IUnitOfWork unitOfWork,
    IShopUpdatesNotifier updates,
    IOptions<GstCatalogueScanOptions> options,
    TimeProvider clock)
{
    private sealed record EvaluatedScanRow(
        Guid RowId,
        GstCatalogueSellableKind Kind,
        Guid SellableId,
        GstCatalogueEvaluationOutcome Outcome,
        long InputVersion,
        string? LotsHash,
        decimal? Price,
        string? Hsn,
        GstSupplyClass SupplyClass,
        decimal? Rate,
        bool Included);

    private sealed record PendingEvaluationBatch(
        GstCatalogueTargetProfile Target,
        IReadOnlyList<GstCatalogueScanRow> Rows,
        Dictionary<Guid, Item> Items,
        Dictionary<Guid, IReadOnlyList<InventoryBatch>> Batches,
        Dictionary<Guid, IReadOnlyList<SupplierBillItemTaxEvidence>> Supplier,
        Dictionary<Guid, Service> Services);

    public async Task RunAsync(ClaimedGstCatalogueScan claim, CancellationToken ct)
    {
        var scanHeader = await ReadScanHeaderAsync(claim, ct);
        if (scanHeader is null)
        {
            return;
        }

        workerSessionScope.Enter(scanHeader.Value.RequestedByUserId, claim.ShopId);

        try
        {
            if (!await EnumerateCataloguePagesAsync(claim, ct))
            {
                return;
            }

            var evalResult = await EvaluatePendingRowsAsync(claim, ct);
            if (!evalResult.ClaimHeld)
            {
                return;
            }

            if (evalResult.RequeueForRetry)
            {
                await ReturnToQueueOnShutdownAsync(claim);
                return;
            }

            await CompleteScanAsync(claim, ct);
            await updates.NotifyShopUpdateAsync("GstCatalogueScanUpdated", claim.ShopId, [], clock.GetUtcNow(), CancellationToken.None);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await ReturnToQueueOnShutdownAsync(claim);
        }
#pragma warning disable CA1031 // Narrowing this catch would propagate previously handled failures.
        catch (Exception)
#pragma warning restore CA1031
        {
            await MarkScanFailedAsync(claim, "GstCatalogueScan.ExecutionFailed");
        }
    }

    private async Task<(Guid RequestedByUserId, int AttemptCount)?> ReadScanHeaderAsync(
        ClaimedGstCatalogueScan claim,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await tenantScope.EnterAsync(claim.ShopId, ct);
        var header = await db.GstCatalogueScans
            .AsNoTracking()
            .Where(s => s.ShopId == claim.ShopId
                && s.Id == claim.ScanId
                && s.Status == GstCatalogueScanStatus.Running
                && s.AttemptCount == claim.AttemptCount)
            .Select(s => new { s.RequestedByUserId, s.AttemptCount })
            .SingleOrDefaultAsync(ct);
        await tx.CommitAsync(ct);
        return header is null ? null : (header.RequestedByUserId, header.AttemptCount);
    }

    private async Task<(bool ClaimHeld, bool RequeueForRetry)> EvaluatePendingRowsAsync(
        ClaimedGstCatalogueScan claim,
        CancellationToken ct)
    {
        var pageSize = Math.Min(options.Value.PageSize, 25);
        var barcodeCache = new Dictionary<string, (ExternalProductLookupResult? Result, bool Failed)>(StringComparer.OrdinalIgnoreCase);
        var hsnLookupCache = new Dictionary<string, (IReadOnlyList<ExternalHsnSuggestion>? Results, bool Failed)>(
            StringComparer.OrdinalIgnoreCase);
        var consecutiveZeroProgress = 0;

        while (!ct.IsCancellationRequested)
        {
            var batch = await LoadPendingBatchForEvaluationAsync(claim, pageSize, ct);
            if (batch is null)
            {
                return (false, false);
            }

            if (batch.Rows.Count == 0)
            {
                return (true, false);
            }

            var evaluatedAt = clock.GetUtcNow();
            var evaluated = await EvaluateBatchOutsideTransactionAsync(batch, barcodeCache, hsnLookupCache, evaluatedAt, ct);
            var outcome = await PersistEvaluatedBatchAsync(claim, evaluated, evaluatedAt, ct);
            if (!outcome.ClaimHeld)
            {
                return (false, false);
            }

            if (outcome.UpdatedCount == 0)
            {
                consecutiveZeroProgress++;
                if (consecutiveZeroProgress >= 3)
                {
                    return (true, true);
                }
            }
            else
            {
                consecutiveZeroProgress = 0;
            }
        }

        return (false, false);
    }

    private async Task<List<EvaluatedScanRow>> EvaluateBatchOutsideTransactionAsync(
        PendingEvaluationBatch batch,
        Dictionary<string, (ExternalProductLookupResult? Result, bool Failed)> barcodeCache,
        Dictionary<string, (IReadOnlyList<ExternalHsnSuggestion>? Results, bool Failed)> hsnLookupCache,
        DateTimeOffset evaluatedAt,
        CancellationToken ct)
    {
        var evaluated = new List<EvaluatedScanRow>(batch.Rows.Count);
        foreach (var row in batch.Rows)
        {
            ct.ThrowIfCancellationRequested();
            if (row.SellableKind == GstCatalogueSellableKind.Service)
            {
                if (!batch.Services.TryGetValue(row.SellableId, out var service))
                {
                    continue;
                }

                var outcome = GstCatalogueEvidenceEvaluator.EvaluateService(service, batch.Target, evaluatedAt);
                evaluated.Add(new EvaluatedScanRow(
                    row.Id, row.SellableKind, service.Id, outcome, service.Version, null,
                    service.Price, service.HsnCode, service.SupplyClass, service.TaxRatePercent, service.TaxIncluded));
                continue;
            }

            if (!batch.Items.TryGetValue(row.SellableId, out var item))
            {
                continue;
            }

            var entry = await EvaluateItemRowAsync((row, item), batch, barcodeCache, hsnLookupCache, evaluatedAt, ct);
            evaluated.Add(entry);
        }

        return evaluated;
    }

    private async Task<EvaluatedScanRow> EvaluateItemRowAsync(
        (GstCatalogueScanRow Row, Item Item) sellable,
        PendingEvaluationBatch batch,
        Dictionary<string, (ExternalProductLookupResult? Result, bool Failed)> barcodeCache,
        Dictionary<string, (IReadOnlyList<ExternalHsnSuggestion>? Results, bool Failed)> hsnLookupCache,
        DateTimeOffset evaluatedAt,
        CancellationToken ct)
    {
        var (row, item) = sellable;
        var itemBatches = batch.Batches.GetValueOrDefault(item.Id, []);
        var supplierEvidence = batch.Supplier.GetValueOrDefault(item.Id, []);
        var lotsHash = GstCatalogueEvidenceEvaluator.ComputeLotsVersionHash(itemBatches);
        decimal? price = itemBatches.Count > 0 ? itemBatches[0].SalesPrice : null;
        var rate = itemBatches.Count > 0 ? itemBatches[0].TaxRatePercent : item.DefaultTaxRatePercent;
        var included = itemBatches.Count > 0 ? itemBatches[0].TaxIncluded : item.DefaultTaxIncluded;

        var localFirst = GstCatalogueEvidenceEvaluator.EvaluateItem(
            item, itemBatches, new(supplierEvidence, null, null, false), batch.Target, evaluatedAt);
        if (localFirst.Status is GstCatalogueScanRowStatus.Applied or GstCatalogueScanRowStatus.ReadyToApply
            || localFirst.ReviewReasonCode == GstCatalogueEvidenceEvaluator.ReasonConflictingLots)
        {
            return new EvaluatedScanRow(
                row.Id, row.SellableKind, item.Id, localFirst, item.Version, lotsHash,
                price, item.HsnCode, item.SupplyClass, rate, included);
        }

        var (barcodeResult, barcodeFailed) = await lookupClient.LookupBarcodeAsync(item.Barcode, barcodeCache, ct);
        var lookupName = barcodeResult?.ProductName ?? item.Name;
        var (hsnSuggestions, hsnFailed) = await lookupClient.LookupHsnAsync(lookupName, hsnLookupCache, ct);
        var outcome = GstCatalogueEvidenceEvaluator.EvaluateItem(
            item, itemBatches, new(
                    supplierEvidence,
                    barcodeResult,
                    hsnSuggestions,
                    barcodeFailed || hsnFailed), batch.Target, evaluatedAt);
        return new EvaluatedScanRow(
            row.Id, row.SellableKind, item.Id, outcome, item.Version, lotsHash,
            price, item.HsnCode, item.SupplyClass, rate, included);
    }

    private async Task<PendingEvaluationBatch?> LoadPendingBatchForEvaluationAsync(
        ClaimedGstCatalogueScan claim,
        int pageSize,
        CancellationToken ct)
    {
        await unitOfWork.BeginTransactionAsync(ct);
        var committed = false;
        try
        {
            await tenantScope.EnterAsync(claim.ShopId, ct);
            var scan = await LoadClaimedScanAsync(claim, ct);
            if (scan is null)
            {
                return null;
            }

            var shop = await db.Shops.AsNoTracking().SingleOrDefaultAsync(s => s.Id == claim.ShopId, ct);
            if (shop is null)
            {
                return null;
            }

            var pending = await repository.GetPendingRowsAsync(claim.ShopId, claim.ScanId, pageSize, ct);
            if (pending.Count == 0)
            {
                await unitOfWork.CommitTransactionAsync(ct);
                committed = true;
                return new PendingEvaluationBatch(BuildTarget(scan, shop), pending, [], [], [], []);
            }

            var itemIds = pending.Where(
                r => r.SellableKind == GstCatalogueSellableKind.Item).Select(r => r.SellableId).Distinct().ToArray();
            var serviceIds = pending.Where(
                r => r.SellableKind == GstCatalogueSellableKind.Service).Select(r => r.SellableId).Distinct().ToArray();

            var items = itemIds.Length == 0
                ? []
                : await db.Items.AsNoTracking().Where(
                    i => i.ShopId == claim.ShopId && itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
            var batches = (await repository.GetNonVoidedBatchesForItemsAsync(claim.ShopId, itemIds, ct))
                .GroupBy(b => b.ItemId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<InventoryBatch>)g.ToList());
            var supplier = (await repository.GetSupplierTaxEvidenceForItemsAsync(claim.ShopId, itemIds, ct))
                .GroupBy(s => s.ItemId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<SupplierBillItemTaxEvidence>)g.ToList());
            var services = serviceIds.Length == 0
                ? []
                : await db.Services.AsNoTracking().Where(
                    s => s.ShopId == claim.ShopId && serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);

            await unitOfWork.CommitTransactionAsync(ct);
            committed = true;
            return new PendingEvaluationBatch(BuildTarget(scan, shop), pending, items, batches, supplier, services);
        }
        finally
        {
            if (!committed)
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    private async Task<(bool ClaimHeld, int UpdatedCount)> PersistEvaluatedBatchAsync(
        ClaimedGstCatalogueScan claim,
        List<EvaluatedScanRow> evaluated,
        DateTimeOffset evaluatedAt,
        CancellationToken ct)
    {
        if (evaluated.Count == 0)
        {
            return (true, 0);
        }

        await unitOfWork.BeginTransactionAsync(ct);
        var committed = false;
        try
        {
            await tenantScope.EnterAsync(claim.ShopId, ct);
            var scan = await LoadClaimedScanAsync(claim, ct);
            if (scan is null)
            {
                return (false, 0);
            }

            var rowIds = evaluated.Select(e => e.RowId).ToArray();
            var trackedRows = (await repository.GetRowsByIdsAsync(claim.ShopId, claim.ScanId, rowIds, ct))
                .ToDictionary(r => r.Id);

            var (liveItemVersions, liveBatchHashes, liveServiceVersions) = await ReadCurrentVersionsAsync(claim, evaluated, ct);

            var updatedCount = 0;
            foreach (var entry in evaluated)
            {
                if (!trackedRows.TryGetValue(entry.RowId, out var row) || row.Status == GstCatalogueScanRowStatus.Applied)
                {
                    continue;
                }

                var liveVersion = entry.Kind == GstCatalogueSellableKind.Item
                    ? liveItemVersions.GetValueOrDefault(entry.SellableId, -1L)
                    : liveServiceVersions.GetValueOrDefault(entry.SellableId, -1L);
                if (liveVersion != entry.InputVersion)
                {
                    continue;
                }

                if (entry.Kind == GstCatalogueSellableKind.Item)
                {
                    var liveLotsHash = liveBatchHashes.GetValueOrDefault(entry.SellableId, "empty");
                    if (!string.Equals(liveLotsHash, entry.LotsHash ?? "empty", StringComparison.Ordinal))
                    {
                        continue;
                    }
                }

                row.RecordEvaluation(
                    entry.InputVersion, entry.LotsHash, entry.Price, entry.Hsn, entry.SupplyClass, entry.Rate, entry.Included,
                    entry.Outcome.Status, entry.Outcome.ProposedHsnCode, entry.Outcome.ProposedSupplyClass,
                    entry.Outcome.ProposedTaxRatePercent, entry.Outcome.EvidenceSource, entry.Outcome.EvidenceSummary,
                    entry.Outcome.EvidenceJson, entry.Outcome.ReviewReasonCode, entry.Outcome.GroupKey, evaluatedAt);
                updatedCount++;
            }

            await unitOfWork.SaveChangesAsync(ct);
            var counts = await repository.CountStatusesAsync(claim.ShopId, claim.ScanId, ct);
            scan.RefreshCounts(counts.Total, counts.Scanned, counts.Ready, counts.NeedsReview, counts.Applied, counts.Failed);
            scan.RenewLease(clock.GetUtcNow().AddSeconds(options.Value.LeaseDurationSeconds));
            await unitOfWork.SaveChangesAsync(ct);
            await unitOfWork.CommitTransactionAsync(ct);
            committed = true;
            return (true, updatedCount);
        }
        finally
        {
            if (!committed)
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    private async Task<(Dictionary<Guid, long> Items, Dictionary<Guid, string> Lots, Dictionary<Guid, long> Services)>
        ReadCurrentVersionsAsync(ClaimedGstCatalogueScan claim, List<EvaluatedScanRow> evaluated, CancellationToken ct)
    {
        // Recheck current item, lot, and service versions before saving fresh evidence so edits made
        // during external lookups never get overwritten by stale classification output.
        var itemIds = evaluated.Where(e => e.Kind == GstCatalogueSellableKind.Item).Select(e => e.SellableId).Distinct().ToArray();
        var serviceIds = evaluated.Where(
            e => e.Kind == GstCatalogueSellableKind.Service).Select(e => e.SellableId).Distinct().ToArray();
        var liveItemVersions = itemIds.Length == 0
            ? []
            : await db.Items.AsNoTracking().Where(i => i.ShopId == claim.ShopId && itemIds.Contains(i.Id))
                .ToDictionaryAsync(i => i.Id, i => (long)i.Version, ct);
        var liveBatchHashes = itemIds.Length == 0
            ? []
            : (await repository.GetNonVoidedBatchesForItemsAsync(claim.ShopId, itemIds, ct))
                .GroupBy(b => b.ItemId)
                .ToDictionary(g => g.Key, g => GstCatalogueEvidenceEvaluator.ComputeLotsVersionHash(g.ToList()));
        var liveServiceVersions = serviceIds.Length == 0
            ? []
            : await db.Services.AsNoTracking().Where(s => s.ShopId == claim.ShopId && serviceIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => (long)s.Version, ct);
        return (liveItemVersions, liveBatchHashes, liveServiceVersions);
    }

    private async Task CompleteScanAsync(ClaimedGstCatalogueScan claim, CancellationToken ct)
    {
        await unitOfWork.BeginTransactionAsync(ct);
        var committed = false;
        try
        {
            await tenantScope.EnterAsync(claim.ShopId, ct);
            var scan = await LoadClaimedScanAsync(claim, ct);
            if (scan is null)
            {
                return;
            }

            var counts = await repository.CountStatusesAsync(claim.ShopId, claim.ScanId, ct);
            scan.RefreshCounts(counts.Total, counts.Scanned, counts.Ready, counts.NeedsReview, counts.Applied, counts.Failed);
            scan.Complete(clock.GetUtcNow());
            await unitOfWork.SaveChangesAsync(ct);
            await unitOfWork.CommitTransactionAsync(ct);
            committed = true;
        }
        finally
        {
            if (!committed)
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    private async Task ReturnToQueueOnShutdownAsync(ClaimedGstCatalogueScan claim)
    {
        await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        try
        {
            await tenantScope.EnterAsync(claim.ShopId, CancellationToken.None);
            var scan = await LoadClaimedScanAsync(claim, CancellationToken.None);
            if (scan is not null)
            {
                scan.ReturnToQueueOnShutdown();
                await unitOfWork.SaveChangesAsync(CancellationToken.None);
            }
            await unitOfWork.CommitTransactionAsync(CancellationToken.None);
        }
#pragma warning disable CA1031 // Narrowing this catch would propagate previously handled failures.
        catch
#pragma warning restore CA1031
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private async Task MarkScanFailedAsync(ClaimedGstCatalogueScan claim, string errorCode)
    {
        await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        try
        {
            await tenantScope.EnterAsync(claim.ShopId, CancellationToken.None);
            var scan = await LoadClaimedScanAsync(claim, CancellationToken.None);
            if (scan is not null)
            {
                scan.Fail(errorCode);
                await unitOfWork.SaveChangesAsync(CancellationToken.None);
            }
            await unitOfWork.CommitTransactionAsync(CancellationToken.None);
        }
#pragma warning disable CA1031 // Narrowing this catch would propagate previously handled failures.
        catch
#pragma warning restore CA1031
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
        }
    }

    private Task<GstCatalogueScan?> LoadClaimedScanAsync(ClaimedGstCatalogueScan claim, CancellationToken ct) =>
        db.GstCatalogueScans.FirstOrDefaultAsync(
            s => s.ShopId == claim.ShopId
                && s.Id == claim.ScanId
                && s.Status == GstCatalogueScanStatus.Running
                && s.AttemptCount == claim.AttemptCount,
            ct);

    private static GstCatalogueTargetProfile BuildTarget(GstCatalogueScan scan, Shop shop) =>
        new(
            scan.TargetTaxRegime,
            scan.TargetGstin,
            scan.TargetStateCode,
            scan.TargetEffectiveDate,
            scan.TargetMinHsnDigits,
            GstCataloguePreparationMappers.MatchesActiveProfile(scan, shop) ? shop.GstConversionRevision : null);
}
