using Intelibill.Domain.Entities;
using Intelibill.Application.Features.Sales.Services.Pricing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Exports.Accounting;

/// <summary>
/// Loads every return posting in a period, with the sales they belong to (also those sold outside
/// the period) and the codes of the credit notes they issued, and projects them. The single source
/// of return figures for sales exports and the P&amp;L.
/// </summary>
public sealed class ReturnAdjustmentReader(
    ISaleReturnRepository saleReturnRepository,
    ISaleRepository saleRepository,
    ICreditNoteRepository creditNoteRepository)
{
    internal async Task<IReadOnlyDictionary<(Guid ReturnId, Guid SaleItemId), decimal>> ReadRecordedCostAllocationsAsync(
        Guid shopId,
        IReadOnlyList<ReturnAdjustmentEntry> postings,
        IReadOnlyCollection<Sale> loadedSales,
        CancellationToken cancellationToken)
    {
        var costs = new Dictionary<(Guid, Guid), decimal>();
        if (postings.Count == 0)
        {
            return costs;
        }

        var saleIds = postings.Select(p => p.SaleId).Distinct().ToArray();
        var byId = loadedSales.ToDictionary(s => s.Id);
        var missing = saleIds.Where(id => !byId.ContainsKey(id)).ToArray();
        if (missing.Length > 0)
        {
            foreach (var sale in await saleRepository.GetByIdsAsync(shopId, missing, cancellationToken))
            {
                byId[sale.Id] = sale;
            }
        }

        var returns = await saleReturnRepository.GetBySaleIdsAsync(shopId, saleIds, cancellationToken);
        foreach (var history in returns.GroupBy(r => r.SaleId))
        {
            if (!byId.TryGetValue(history.Key, out var sale))
            {
                continue;
            }

            foreach (var allocation in SaleReturnCostAllocator.Allocate(sale, history.ToList()))
            {
                costs[allocation.Key] = allocation.Value;
            }
        }
        return costs;
    }

    public async Task<IReadOnlyList<ReturnAdjustmentEntry>> ReadAsync(
        Guid shopId,
        DateOnly from,
        DateOnly to,
        IReadOnlyCollection<Sale> loadedSales,
        CancellationToken cancellationToken)
    {
        var returns = await saleReturnRepository.GetPostedInRangeAsync(shopId, from, to, cancellationToken);
        if (returns.Count == 0)
        {
            return [];
        }

        var salesById = loadedSales
            .GroupBy(s => s.Id)
            .ToDictionary(g => g.Key, g => g.First());
        var missingSaleIds = returns
            .Select(r => r.SaleId)
            .Distinct()
            .Where(id => !salesById.ContainsKey(id))
            .ToArray();
        if (missingSaleIds.Length > 0)
        {
            foreach (var sale in await saleRepository.GetByIdsAsync(shopId, missingSaleIds, cancellationToken))
            {
                salesById[sale.Id] = sale;
            }
        }

        var returnIdsWithStoreCredit = returns
            .Where(r => r.Settlements.Any(s => s.Kind == ReturnSettlementKind.StoreCreditIssued))
            .Select(r => r.Id)
            .ToArray();
        var creditNoteCodes = returnIdsWithStoreCredit.Length == 0
            ? []
            : (await creditNoteRepository.GetByReturnIdsAsync(shopId, returnIdsWithStoreCredit, cancellationToken))
                .ToDictionary(note => note.Id, note => note.Code);

        return ReturnAdjustmentProjector.Project(returns, salesById, creditNoteCodes, from, to);
    }
}
