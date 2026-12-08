namespace Intelibill.Application.Common.Audit;

public static partial class AuditActions
{
    public const string SupplierBillBooked = "SupplierBill.Booked";
    public const string SupplierBillVoided = "SupplierBill.Voided";

    public const string SupplierReturnRecorded = "SupplierReturn.Recorded";
    public const string SupplierReturnCreditAccepted = "SupplierReturn.CreditAccepted";

    public const string PurchaseReceiptReversed = "PurchaseReceipt.Reversed";
    public const string PurchaseReceiptCostCorrected = "PurchaseReceipt.CostCorrected";

    public const string PurchaseOrderCreated = "PurchaseOrder.Created";
    public const string PurchaseOrderUpdated = "PurchaseOrder.Updated";
    public const string PurchaseOrderDeleted = "PurchaseOrder.Deleted";
    public const string PurchaseOrderPlaced = "PurchaseOrder.Placed";
    public const string PurchaseOrderReceived = "PurchaseOrder.Received";
    public const string PurchaseOrderCancelled = "PurchaseOrder.Cancelled";
    public const string PurchaseOrderClosed = "PurchaseOrder.Closed";

    public const string ExpenseRecorded = "Expense.Recorded";
    public const string ExpenseCorrected = "Expense.Corrected";

    public const string InventoryAdjustmentRecorded = "InventoryAdjustment.Recorded";
    public const string InventoryAdjustmentVoided = "InventoryAdjustment.Voided";
    public const string StockCountRecorded = "StockCount.Recorded";
    public const string BatchDispositionRecorded = "BatchDisposition.Recorded";
    public const string InventoryBatchPricingChanged = "InventoryBatch.PricingChanged";
    public const string InventoryBatchExpiryRevised = "InventoryBatch.ExpiryRevised";
    public const string InventoryBatchVoided = "InventoryBatch.Voided";
    public const string InventoryBatchSupplierReassigned = "InventoryBatch.SupplierReassigned";
}
