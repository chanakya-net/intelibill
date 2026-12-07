namespace Intelibill.Application.Features.Exports.Accounting;

/// <summary>A physical quantity and its recorded value. A ledger is required only for a financial inventory allocation.</summary>
public sealed record AccountingInventoryLine(
    string StockItem,
    string Batch,
    string Unit,
    int QuantityScale,
    decimal Quantity,
    decimal Rate,
    decimal Amount,
    bool IsStockIn,
    string? Ledger,
    bool IsDebit);
