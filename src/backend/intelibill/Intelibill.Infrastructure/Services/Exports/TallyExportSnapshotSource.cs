using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed class TallyExportSnapshotSource(
    ApplicationDbContext db,
    TallyExportCatalog catalog,
    ITallySupplementalVouchers supplemental,
    ITallyInventoryExport inventory)
{
    internal async Task<ErrorOr<TallyPreparedExport>> LoadAsync(
        TallyRenderRequest request,
        Shop shop,
        TallyProfileDto profile,
        TallyLedgerResolver ledgers,
        IDbContextTransaction transaction,
        int remainingRows,
        CancellationToken ct)
    {
        var banks = await catalog.ReadBankNamesAsync(shop.Id, remainingRows, ct);
        if (banks.IsError)
        {
            return banks.Errors;
        }
        remainingRows -= banks.Value.SourceRows;

        IReadOnlyList<TallyStockMaster> stock = [];
        if (request.Scope != TallyExportScope.Vouchers)
        {
            var masters = await catalog.PopulateMastersAsync(shop.Id, ledgers, banks.Value, profile, remainingRows, ct);
            if (masters.IsError)
            {
                return masters.Errors;
            }
            stock = masters.Value.Stock;
            remainingRows -= masters.Value.SourceRows;
        }

        var snapshot = new ExportReadSnapshot(db, transaction) { CaptureTallyEvidence = true };
        var window = new ExportWindow(request.From, request.To);
        var sales = await TallySalesSource.ReadAsync(snapshot, shop.Id, window, ledgers, banks.Value.BankNames, remainingRows, ct);
        if (sales.IsError)
        {
            return sales.Errors;
        }
        remainingRows -= sales.Value.SourceRows;

        var additional = await supplemental.ReadAsync(shop.Id, request.From, request.To, request.Now, ledgers, remainingRows, ct);
        if (additional.IsError)
        {
            return additional.Errors;
        }

        if (request.Scope == TallyExportScope.Masters)
        {
            return new TallyPreparedExport(ledgers, [], new HashSet<string>(StringComparer.Ordinal), stock);
        }

        return await LoadVoucherSourcesAsync(request, shop, profile, ledgers, stock, sales.Value, additional.Value, remainingRows, ct);
    }

    private async Task<ErrorOr<TallyPreparedExport>> LoadVoucherSourcesAsync(
        TallyRenderRequest request,
        Shop shop,
        TallyProfileDto profile,
        TallyLedgerResolver ledgers,
        IReadOnlyList<TallyStockMaster> stock,
        TallySupplementalResult sales,
        TallySupplementalResult additional,
        int remainingRows,
        CancellationToken ct)
    {
        var vouchers = sales.Vouchers.Concat(additional.Vouchers).ToList();
        var voided = new HashSet<string>(additional.VoidedRemoteIds, StringComparer.Ordinal);
        voided.UnionWith(sales.VoidedRemoteIds);
        voided.UnionWith(additional.VoidedRemoteIds
            .Where(id => Guid.TryParseExact(id, "D", out _))
            .Select(id => $"{id}-stock"));
        var budget = remainingRows - additional.SourceRows;
        if (profile.InvoiceMode == TallyProfileRules.ItemInvoice)
        {
            return await WithInventoryAsync(request, shop, ledgers, vouchers, voided, stock, budget, ct);
        }

        if (request.BatchId is not null)
        {
            var adjustments = await ReadVoidedAdjustmentsAsync(request, shop, budget, ct);
            if (adjustments.IsError)
            {
                return adjustments.Errors;
            }
            voided.UnionWith(adjustments.Value.Select(id => id.ToString("D")));
        }

        return new TallyPreparedExport(ledgers, vouchers, voided, stock);
    }

    private Task<ErrorOr<List<Guid>>> ReadVoidedAdjustmentsAsync(
        TallyRenderRequest request, Shop shop, int remainingRows, CancellationToken ct)
    {
        var zone = BusinessTimeZones.Resolve(shop.BusinessTimeZoneId);
        var start = TallyBusinessDates.StartUtc(request.From, zone);
        var end = TallyBusinessDates.EndUtc(request.To, zone);
        var query = db.InventoryAdjustments.AsNoTracking()
            .Where(adjustment => adjustment.ShopId == shop.Id && adjustment.VoidedAt >= start && adjustment.VoidedAt < end)
            .OrderBy(adjustment => adjustment.Id)
            .Select(adjustment => adjustment.Id);
        return new TallySourceBudget(remainingRows).ReadAsync(query, ct);
    }

    private async Task<ErrorOr<TallyPreparedExport>> WithInventoryAsync(
        TallyRenderRequest request,
        Shop shop,
        TallyLedgerResolver ledgers,
        List<AccountingVoucher> vouchers,
        HashSet<string> voided,
        IReadOnlyList<TallyStockMaster> stock,
        int budget,
        CancellationToken ct)
    {
        var enriched = await inventory.LoadAsync(
            shop.Id, request.From, request.To, BusinessTimeZones.Resolve(shop.BusinessTimeZoneId),
            vouchers, ledgers.Sales, (rate, _) => TallySupplementalVouchers.PurchaseLedger(ledgers, rate), budget, ct);
        if (enriched.IsError)
        {
            return enriched.Errors;
        }

        voided.UnionWith(enriched.Value.VoidedRemoteIds);
        return new TallyPreparedExport(ledgers, enriched.Value.Vouchers, voided, stock, IncludesInventory: true);
    }
}

internal sealed record TallyPreparedExport(
    TallyLedgerResolver Ledgers,
    IReadOnlyList<AccountingVoucher> Vouchers,
    IReadOnlySet<string> VoidedVouchers,
    IReadOnlyList<TallyStockMaster> Stock,
    bool IncludesInventory = false);
