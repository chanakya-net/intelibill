using Intelibill.Infrastructure.Data.Records;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using SaleHistoryFilter = Intelibill.Domain.Interfaces.Repositories.SaleHistoryFilter;
using SaleHistoryReadModel = Intelibill.Domain.Interfaces.Repositories.SaleHistoryReadModel;
using SalesHistorySummaryReadModel = Intelibill.Domain.Interfaces.Repositories.SalesHistorySummaryReadModel;

namespace Intelibill.Infrastructure.Repositories;

internal sealed partial class SaleRepository
{
    public async Task<(IReadOnlyList<SaleHistoryReadModel> Items, int TotalCount)> GetHistoryAsync(
        SaleHistoryFilter filter,
        CancellationToken cancellationToken = default)
    {
        var query = BuildHistoryBaseQuery(filter);
        query = ApplyHistorySearch(query, filter);
        query = ApplyHistoryStatus(query, filter);

        var totalCount = await query.CountAsync(cancellationToken);

        var page = await query
            .OrderByDescending(s => s.SoldAt)
            .ThenByDescending(s => s.Id)
            .Skip((filter.PageNumber - 1) * filter.PageSize)
            .Take(filter.PageSize)
            .Select(s => new
            {
                s.Id,
                s.InvoiceNumber,
                s.CustomerId,
                s.PaymentMethod,
                s.SoldAt,
                s.PaidAmount,
                s.DueAmount,
                s.TotalBeforeDiscount,
                s.TotalDiscountAmount,
                s.TotalAmount,
                s.TotalTaxAmount,
                s.CustomerName,
                s.CustomerPhone,
                s.CreditNoteAppliedAmount,
                s.Status,
                CancellationReference = _context.Set<SaleCancellation>().Where(
                    c => c.ShopId == filter.ShopId && c.SaleId == s.Id).Select(c => c.ReferenceNumber).FirstOrDefault(),
                CancelledAt = _context.Set<SaleCancellation>().Where(
                    c => c.ShopId == filter.ShopId && c.SaleId == s.Id).Select(c => (DateTimeOffset?)c.CancelledAt).FirstOrDefault(),
                ItemCount = _context.SaleItems.Count(i => i.SaleId == s.Id),
            })
            .ToListAsync(cancellationToken);

        var saleIds = page.Select(x => x.Id).ToList();
        var lookup = await LoadActiveReturnsBySaleIdAsync(filter.ShopId, saleIds, cancellationToken);

        var items = page
            .Select(s =>
            {
                var hasActiveReturn = lookup.TryGetValue(s.Id, out var returnData);
                return new SaleHistoryReadModel(
                    s.Id,
                    s.InvoiceNumber,
                    s.CustomerId,
                    s.PaymentMethod,
                    s.SoldAt,
                    s.PaidAmount,
                    s.DueAmount,
                    s.TotalBeforeDiscount,
                    s.TotalDiscountAmount,
                    s.TotalAmount,
                    s.TotalTaxAmount,
                    s.CustomerName,
                    s.CustomerPhone,
                    s.ItemCount,
                    hasActiveReturn ? returnData.ReturnNumbers : [],
                    s.Status == SaleStatus.Cancelled ? "cancelled" : DeriveStatus(s.DueAmount, hasActiveReturn),
                    hasActiveReturn ? returnData.RefundAmount : 0m,
                    hasActiveReturn ? returnData.DueReductionAmount : 0m,
                    s.CreditNoteAppliedAmount)
                {
                    CancellationReference = s.CancellationReference,
                    CancelledAt = s.CancelledAt,
                };
            })
            .ToList();

        return (items, totalCount);
    }

    private IQueryable<Sale> BuildHistoryBaseQuery(SaleHistoryFilter filter)
    {
        return _context.Sales
            .AsNoTracking()
            .Where(s =>
                s.ShopId == filter.ShopId
                && s.BusinessDate >= filter.StartDate
                && s.BusinessDate <= filter.EndDate);
    }

    private IQueryable<Sale> ApplyHistorySearch(IQueryable<Sale> query, SaleHistoryFilter filter)
    {
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            var amountMatch = decimal.TryParse(term, out var parsedAmount);
            query = query.Where(s =>
                EF.Functions.ILike(s.InvoiceNumber, $"%{term}%")
                || EF.Functions.ILike(s.CustomerName!, $"%{term}%")
                || EF.Functions.ILike(s.CustomerPhone!, $"%{term}%")
                || _context.SaleReturns.Any(r =>
                    r.ShopId == filter.ShopId
                    && r.SaleId == s.Id
                    && !r.IsVoided
                    && EF.Functions.ILike(r.ReturnNumber, $"%{term}%"))
                || (amountMatch && s.TotalAmount == parsedAmount));
        }

        return query;
    }

    private IQueryable<Sale> ApplyHistoryStatus(IQueryable<Sale> query, SaleHistoryFilter filter)
    {
        var status = NormalizeStatus(filter.Status);
        if (status is SaleHistoryStatus.Cancelled)
        {
            query = query.Where(s => s.Status == SaleStatus.Cancelled);
        }
        else if (status is not null)
        {
            query = query.Where(s => s.Status != SaleStatus.Cancelled);
        }

        if (status is SaleHistoryStatus.Refunded)
        {
            query = query.Where(s =>
                _context.SaleReturns.Any(r => r.ShopId == filter.ShopId && r.SaleId == s.Id && !r.IsVoided));
        }
        else if (status is SaleHistoryStatus.Paid)
        {
            query = query.Where(s =>
                !_context.SaleReturns.Any(r => r.ShopId == filter.ShopId && r.SaleId == s.Id && !r.IsVoided)
                && s.DueAmount == 0m);
        }
        else if (status is SaleHistoryStatus.PartiallyPaid)
        {
            query = query.Where(s =>
                !_context.SaleReturns.Any(r => r.ShopId == filter.ShopId && r.SaleId == s.Id && !r.IsVoided)
                && s.DueAmount > 0m);
        }
        else if (status is SaleHistoryStatus.Unknown)
        {
            query = query.Where(s =>
                !_context.SaleReturns.Any(r => r.ShopId == filter.ShopId && r.SaleId == s.Id && !r.IsVoided)
                && s.DueAmount < 0m);
        }

        return query;
    }

    private async Task<Dictionary<Guid, (IReadOnlyList<string> ReturnNumbers, decimal RefundAmount, decimal DueReductionAmount)>>
        LoadActiveReturnsBySaleIdAsync(Guid shopId, List<Guid> saleIds, CancellationToken cancellationToken)
    {
        var returnsBySaleId = await _context.SaleReturns
            .AsNoTracking()
            .Where(r => r.ShopId == shopId && saleIds.Contains(r.SaleId) && !r.IsVoided)
            .Select(r => new { r.SaleId, r.ReturnNumber, r.TotalRefundAmount, r.DueReductionAmount })
            .ToListAsync(cancellationToken);

        return returnsBySaleId
            .GroupBy(x => x.SaleId)
            .ToDictionary(
                g => g.Key,
                g => (
                    ReturnNumbers: (IReadOnlyList<string>)g.Select(x => x.ReturnNumber).ToList(),
                    RefundAmount: g.Sum(x => x.TotalRefundAmount),
                    DueReductionAmount: g.Sum(x => x.DueReductionAmount)));
    }

    private static string DeriveStatus(decimal dueAmount, bool hasActiveReturn)
    {
        if (hasActiveReturn)
        {
            return "refunded";
        }

        if (dueAmount > 0m)
        {
            return "partiallyPaid";
        }

        if (dueAmount == 0m)
        {
            return "paid";
        }

        return "unknown";
    }

    public async Task<SalesHistorySummaryReadModel> GetHistorySummaryAsync(
        Guid shopId,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken cancellationToken = default)
    {
        var salesInRange = _context.Sales
            .AsNoTracking()
            .Where(s =>
                s.ShopId == shopId
                && s.BusinessDate >= startDate
                && s.BusinessDate <= endDate);

        var invoices = await salesInRange
            .GroupBy(_ => 1)
            .Select(group => new { Count = group.Count(), Amount = group.Sum(s => s.TotalAmount) })
            .SingleOrDefaultAsync(cancellationToken);
        var saleIdsInRange = salesInRange.Select(s => s.Id);

        var refundAmount = await _context.SaleReturns
            .AsNoTracking()
            .Where(r =>
                r.ShopId == shopId
                && !r.IsVoided
                && saleIdsInRange.Contains(r.SaleId))
            .SumAsync(r => (decimal?)r.TotalRefundAmount, cancellationToken) ?? 0m;

        var cancellations = _context.Set<SaleCancellation>().AsNoTracking()
            .Where(c => c.ShopId == shopId && c.BusinessDate >= startDate && c.BusinessDate <= endDate);
        var cancelled = await cancellations
            .GroupBy(_ => 1)
            .Select(group => new { Count = group.Count(), Amount = group.Sum(c => c.TotalAmount) })
            .SingleOrDefaultAsync(cancellationToken);
        var cancellationAmount = cancelled?.Amount ?? 0m;

        return new SalesHistorySummaryReadModel(
            PeriodSales: (invoices?.Amount ?? 0m) - refundAmount - cancellationAmount,
            InvoiceCount: invoices?.Count ?? 0,
            RefundAmount: refundAmount,
            CancellationAmount: cancellationAmount,
            CancellationCount: cancelled?.Count ?? 0);
    }

    private enum SaleHistoryStatus
    {
        Cancelled,
        Refunded,
        Paid,
        PartiallyPaid,
        Unknown,
    }

    private static SaleHistoryStatus? NormalizeStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return null;
        }

        return status.Trim().ToLowerInvariant() switch
        {
            "cancelled" => SaleHistoryStatus.Cancelled,
            "refunded" or "returned" => SaleHistoryStatus.Refunded,
            "paid" => SaleHistoryStatus.Paid,
            "partiallypaid" => SaleHistoryStatus.PartiallyPaid,
            "unknown" => SaleHistoryStatus.Unknown,
            _ => null,
        };
    }
}
