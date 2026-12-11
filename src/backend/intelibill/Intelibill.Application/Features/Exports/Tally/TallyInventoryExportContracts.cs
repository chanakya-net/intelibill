using ErrorOr;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Exports.Tally;

public interface ITallyInventoryExport
{
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    Task<ErrorOr<TallyInventoryExportResult>> LoadAsync(
        Guid shopId,
        DateOnly from,
        DateOnly toInclusive,
        TimeZoneInfo shopTimeZone,
        IReadOnlyList<AccountingVoucher> vouchers,
        Func<decimal, string?, string> salesLedger,
        Func<decimal, string?, string> purchaseLedger,
        int remainingSourceRows,
        CancellationToken ct);
#pragma warning restore IB1004
}

public sealed record TallyInventoryExportResult(
    IReadOnlyList<AccountingVoucher> Vouchers,
    IReadOnlyList<string> VoidedRemoteIds,
    int SourceRows);

public sealed record TallyStockMaster(
    Guid Id,
    string Name,
    string? UnitCode,
    int QuantityScale,
    string? HsnCode,
    decimal Rate,
    GstSupplyClass SupplyClass);
