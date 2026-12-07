using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.FinancialOperations;

/// <summary>Route slugs for <see cref="FinancialOperationType"/>; the web client uses the same ones.</summary>
public static class FinancialOperationTypes
{
    public const string SaleCancellation = "sale-cancellation";
    public const string PurchaseOrderReceipt = "purchase-order-receipt";
    public const string ReceiptCostCorrection = "receipt-cost-correction";
    public const string CustomerPayment = "customer-payment";
    public const string SupplierPayment = "supplier-payment";
    public const string SupplierBillRecord = "supplier-bill-record";
    public const string SupplierBillVoid = "supplier-bill-void";

    public static FinancialOperationType? FromSlug(string slug) => slug switch
    {
        "batch-disposition" => FinancialOperationType.BatchDisposition,
        "expense-record" => FinancialOperationType.ExpenseRecord,
        "expense-correction" => FinancialOperationType.ExpenseCorrection,
        "sale-return" => FinancialOperationType.SaleReturn,
        "sale-return-void" => FinancialOperationType.SaleReturnVoid,
        SaleCancellation => FinancialOperationType.SaleCancellation,
        "supplier-return" => FinancialOperationType.SupplierReturn,
        "supplier-return-credit" => FinancialOperationType.SupplierReturnCredit,
        "purchase-receipt-reversal" => FinancialOperationType.PurchaseReceiptReversal,
        PurchaseOrderReceipt => FinancialOperationType.PurchaseOrderReceipt,
        ReceiptCostCorrection => FinancialOperationType.ReceiptCostCorrection,
        CustomerPayment => FinancialOperationType.CustomerPayment,
        SupplierPayment => FinancialOperationType.SupplierPayment,
        SupplierBillRecord => FinancialOperationType.SupplierBillRecord,
        SupplierBillVoid => FinancialOperationType.SupplierBillVoid,
        "supplier-payable-basis-switch" => FinancialOperationType.SupplierPayableBasisSwitch,
        "inventory-cost-basis-switch" => FinancialOperationType.InventoryCostBasisSwitch,
        _ => null,
    };

    public static string ToSlug(FinancialOperationType type) => type switch
    {
        FinancialOperationType.BatchDisposition => "batch-disposition",
        FinancialOperationType.ExpenseRecord => "expense-record",
        FinancialOperationType.ExpenseCorrection => "expense-correction",
        FinancialOperationType.SaleReturn => "sale-return",
        FinancialOperationType.SaleReturnVoid => "sale-return-void",
        FinancialOperationType.SaleCancellation => SaleCancellation,
        FinancialOperationType.SupplierReturn => "supplier-return",
        FinancialOperationType.SupplierReturnCredit => "supplier-return-credit",
        FinancialOperationType.PurchaseReceiptReversal => "purchase-receipt-reversal",
        FinancialOperationType.PurchaseOrderReceipt => PurchaseOrderReceipt,
        FinancialOperationType.ReceiptCostCorrection => ReceiptCostCorrection,
        FinancialOperationType.CustomerPayment => CustomerPayment,
        FinancialOperationType.SupplierPayment => SupplierPayment,
        FinancialOperationType.SupplierBillRecord => SupplierBillRecord,
        FinancialOperationType.SupplierBillVoid => SupplierBillVoid,
        FinancialOperationType.SupplierPayableBasisSwitch => "supplier-payable-basis-switch",
        FinancialOperationType.InventoryCostBasisSwitch => "inventory-cost-basis-switch",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };
}
