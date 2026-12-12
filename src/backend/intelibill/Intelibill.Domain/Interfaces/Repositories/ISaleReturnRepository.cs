using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Interfaces.Repositories;

/// <summary>Immutable GST credit-note return period and buyer scope needed to fence a void against filed returns.</summary>
public sealed record GstCreditNoteVoidFence(int ReturnPeriod, BuyerScope BuyerScope);

/// <summary>Immutable pre-lock facts of a return needed to fence its sale and credit-note period on void.</summary>
public sealed record SaleReturnVoidTarget(
    Guid SaleId,
    DateOnly? CreditNoteMonthStart,
    GstCreditNoteVoidFence? CreditNote = null);

public interface ISaleReturnRepository : IRepository<SaleReturn>
{
    Task<SaleReturn?> GetByIdAsync(Guid shopId, Guid saleReturnId, CancellationToken cancellationToken = default);
    /// <summary>The sale a return belongs to, read without tracking: it never changes, so it may be read before the sale lock.</summary>
    Task<Guid?> GetSaleIdAsync(Guid shopId, Guid saleReturnId, CancellationToken cancellationToken = default);
    /// <summary>Reads the immutable sale id and optional credit-note month start before acquiring locks for a void.</summary>
    Task<SaleReturnVoidTarget?> GetVoidTargetAsync(Guid shopId, Guid saleReturnId, CancellationToken cancellationToken = default);
    /// <summary>Reads a return without tracking for printing its frozen GST credit note.</summary>
    Task<SaleReturn?> GetCreditNoteAsync(Guid shopId, Guid saleReturnId, CancellationToken cancellationToken = default);
    Task<SaleReturn?> GetByIdWithItemsAsync(Guid shopId, Guid saleReturnId, CancellationToken cancellationToken = default);
    Task<SaleReturn?> GetByReturnNumberAsync(Guid shopId, string returnNumber, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SaleReturn>> GetByShopAndDateRangeAsync(
        Guid shopId,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken cancellationToken = default);
    /// <summary>
    /// Returns with an accounting posting inside the UTC date range: recorded in it, voided in it, or
    /// both. Items and settlement legs included.
    /// </summary>
    Task<IReadOnlyList<SaleReturn>> GetPostedInRangeAsync(
        Guid shopId,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken cancellationToken = default);
    /// <summary>Full histories including voided returns and their lines for cumulative cost allocation.</summary>
    Task<IReadOnlyList<SaleReturn>> GetBySaleIdsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> saleIds,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SaleReturn>> GetBySaleAsync(Guid shopId, Guid saleId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SaleReturnItem>> GetLinesBySaleItemAsync(
        Guid shopId,
        Guid saleItemId,
        CancellationToken cancellationToken = default);
}
