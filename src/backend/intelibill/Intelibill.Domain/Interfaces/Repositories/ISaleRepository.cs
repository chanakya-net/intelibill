using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Interfaces.Repositories;

public interface ISaleRepository : IRepository<Sale>
{
    Task<bool> ExistsAsync(Guid shopId, Guid saleId, CancellationToken cancellationToken = default);
    Task<Sale?> GetByIdAsync(Guid saleId, Guid shopId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes the row locks that serialize every return, return void and credit-note decision on the
    /// sale: the sale's customer, when it has one, and then the sale. Must run inside a transaction
    /// and before the sale, its returns, its credit notes or the customer's balance are read, so that
    /// everything read afterwards is current. Also bounds every later lock wait in the transaction.
    /// </summary>
    Task<RowLockOutcome> LockForReturnMutationAsync(Guid shopId, Guid saleId, CancellationToken cancellationToken = default);
    Task LockIdempotencyKeyAsync(Guid shopId, Guid actorUserId, string idempotencyKey, CancellationToken cancellationToken);
    Task<Sale?> GetByIdempotencyKeyAsync(
        Guid shopId,
        Guid actorUserId,
        string idempotencyKey,
        CancellationToken cancellationToken = default);
    Task<Sale?> GetByClientSaleIdAsync(Guid shopId, string deviceId, string clientSaleId, CancellationToken cancellationToken = default);
    Task<Sale?> GetByInvoiceNumberAsync(Guid shopId, string invoiceNumber, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Sale>> GetByShopAsync(Guid shopId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Sale>> GetByIdsAsync(Guid shopId, IReadOnlyCollection<Guid> saleIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Sale>> GetByCustomerAsync(Guid shopId, Guid customerId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Sale>> GetByShopAndDateAsync(Guid shopId, DateOnly reportingDay, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Sale>> GetByShopAndDateRangeAsync(
        Guid shopId,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DashboardLatestSaleReadModel>> GetLatestDashboardSalesAsync(
        Guid shopId,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SalesTrendBucketReadModel>> GetDailySalesTrendAsync(
        Guid shopId,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<SaleHistoryReadModel> Items, int TotalCount)> GetHistoryAsync(
        SaleHistoryFilter filter,
        CancellationToken cancellationToken = default);

    Task<SalesHistorySummaryReadModel> GetHistorySummaryAsync(
        Guid shopId,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, CustomerSalesMetricsReadModel>> GetCustomerSalesMetricsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> customerIds,
        UtcDateWindow month,
        CancellationToken cancellationToken = default);
}

public sealed record SaleHistoryFilter(
    Guid ShopId,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Search,
    string? Status,
    int PageNumber,
    int PageSize);

public sealed record SaleHistoryReadModel(
    Guid SaleId,
    string InvoiceNumber,
    Guid? CustomerId,
    PaymentMethod PaymentMethod,
    DateTimeOffset SoldAt,
    decimal PaidAmount,
    decimal DueAmount,
    decimal TotalBeforeDiscount,
    decimal TotalDiscountAmount,
    decimal TotalAmount,
    decimal TotalTaxAmount,
    string? CustomerName,
    string? CustomerPhone,
    int ItemCount,
    IReadOnlyList<string> ReturnNumbers,
    string Status,
    decimal RefundAmount,
    decimal DueReductionAmount,
    decimal CreditNoteAppliedAmount)
{
    public string? CancellationReference { get; init; }
    public DateTimeOffset? CancelledAt { get; init; }
}

public sealed record SalesHistorySummaryReadModel(
    decimal PeriodSales,
    int InvoiceCount,
    decimal RefundAmount,
    decimal CancellationAmount = 0m,
    int CancellationCount = 0);

public sealed record DashboardLatestSaleReadModel(
    Guid SaleId,
    string InvoiceNumber,
    string CustomerDisplayName,
    DateTimeOffset SoldAt,
    decimal TotalAmount)
{
    public SaleStatus Status { get; init; }
    public string? CancellationReference { get; init; }
    public DateTimeOffset? CancelledAt { get; init; }
}

public sealed record SalesTrendBucketReadModel(
    DateOnly Date,
    decimal GrossSales,
    decimal ReturnAmount,
    decimal CancellationAmount = 0m);

public sealed record CustomerSalesMetricsReadModel(
    Guid CustomerId,
    int PurchaseCount,
    decimal LifetimeRevenue,
    decimal CurrentMonthRevenue);
