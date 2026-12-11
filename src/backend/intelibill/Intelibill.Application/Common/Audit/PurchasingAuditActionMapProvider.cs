using System.Globalization;
using Intelibill.Domain.Events;

namespace Intelibill.Application.Common.Audit;

public sealed class PurchasingAuditActionMapProvider : IAuditDomainEventMapProvider
{
#pragma warning disable CA1062 // An explicit null guard on builder would change exception behavior.
    public void Configure(AuditActionMapBuilder builder)
    {
        ConfigureSupplierBills(builder);
        ConfigureSupplierReturnsAndReceipts(builder);
        ConfigurePurchaseOrders(builder);
        ConfigureExpenses(builder);
    }
#pragma warning restore CA1062

    private static void ConfigureSupplierBills(AuditActionMapBuilder builder)
    {
        builder.Map<SupplierBillBookedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.SupplierBillBooked,
                AuditCategory.Fact,
                new AuditEntityRef("SupplierBill", e.SupplierBillId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["supplierId"] = e.SupplierId.ToString("D"),
                    ["documentType"] = e.DocumentType.ToString(),
                    ["source"] = e.Source.ToString(),
                    ["documentNumber"] = e.DocumentNumber,
                    ["documentDate"] = FormatDate(e.DocumentDate),
                    ["bookingDate"] = FormatDate(e.BookingDate),
                    ["returnPeriod"] = e.ReturnPeriod.ToString(CultureInfo.InvariantCulture),
                    ["taxableTotal"] = AuditEventWriter.FormatDecimal(e.TaxableTotal),
                    ["documentTotal"] = AuditEventWriter.FormatDecimal(e.DocumentTotal),
                    ["payableAmount"] = AuditEventWriter.FormatDecimal(e.PayableAmount),
                    ["lineCount"] = e.LineCount.ToString(CultureInfo.InvariantCulture),
                    ["reverseCharge"] = FormatBool(e.ReverseCharge),
                })));

        builder.Map<SupplierBillVoidedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.SupplierBillVoided,
                AuditCategory.Fact,
                new AuditEntityRef("SupplierBill", e.SupplierBillId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["supplierId"] = e.SupplierId.ToString("D"),
                    ["documentType"] = e.DocumentType.ToString(),
                    ["documentNumber"] = e.DocumentNumber,
                    ["documentTotal"] = AuditEventWriter.FormatDecimal(e.DocumentTotal),
                    ["voidReason"] = e.VoidReason,
                })));
    }

    private static void ConfigureSupplierReturnsAndReceipts(AuditActionMapBuilder builder)
    {
        builder.Map<SupplierReturnRecordedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.SupplierReturnRecorded,
                AuditCategory.Fact,
                new AuditEntityRef("SupplierReturn", e.SupplierReturnId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["supplierId"] = e.SupplierId.ToString("D"),
                    ["returnNumber"] = e.ReturnNumber,
                    ["businessDate"] = FormatDate(e.BusinessDate),
                    ["reason"] = e.Reason,
                })));

        builder.Map<SupplierReturnCreditAcceptedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.SupplierReturnCreditAccepted,
                AuditCategory.Fact,
                new AuditEntityRef("SupplierReturn", e.SupplierReturnId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["supplierId"] = e.SupplierId.ToString("D"),
                    ["returnNumber"] = e.ReturnNumber,
                    ["creditId"] = e.CreditId?.ToString("D"),
                    ["acceptedAmount"] = AuditEventWriter.FormatDecimal(e.AcceptedAmount),
                    ["creditLineCount"] = e.CreditLineCount.ToString(CultureInfo.InvariantCulture),
                })));

        builder.Map<PurchaseReceiptReversedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.PurchaseReceiptReversed,
                AuditCategory.Fact,
                new AuditEntityRef("PurchaseReceiptReversal", e.ReversalId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["receiptValueId"] = e.ReceiptValueId.ToString("D"),
                    ["reference"] = e.Reference,
                    ["quantity"] = AuditEventWriter.FormatDecimal(e.Quantity),
                    ["effectiveAmount"] = AuditEventWriter.FormatDecimal(e.EffectiveAmount),
                    ["businessDate"] = FormatDate(e.BusinessDate),
                    ["reason"] = e.Reason,
                })));

        builder.Map<PurchaseReceiptCostCorrectedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.PurchaseReceiptCostCorrected,
                AuditCategory.Fact,
                new AuditEntityRef("PurchaseReceiptCostAdjustment", e.CostAdjustmentId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["receiptValueId"] = e.ReceiptValueId.ToString("D"),
                    ["batchId"] = e.InventoryBatchId.ToString("D"),
                    ["priorTotalCost"] = AuditEventWriter.FormatDecimal(e.PriorTotalCost),
                    ["revisedTotalCost"] = AuditEventWriter.FormatDecimal(e.RevisedTotalCost),
                    ["delta"] = AuditEventWriter.FormatDecimal(e.Delta),
                    ["reason"] = e.Reason,
                })));
    }

    private static void ConfigurePurchaseOrders(AuditActionMapBuilder builder)
    {
        ConfigurePurchaseOrderDraftEvents(builder);
        ConfigurePurchaseOrderLifecycleEvents(builder);
    }

    private static void ConfigurePurchaseOrderDraftEvents(AuditActionMapBuilder builder)
    {
        builder.Map<PurchaseOrderCreatedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.PurchaseOrderCreated,
                AuditCategory.Fact,
                new AuditEntityRef("PurchaseOrder", e.PurchaseOrderId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["supplierId"] = e.SupplierId?.ToString("D"),
                    ["purchaseOrderNumber"] = e.PurchaseOrderNumber,
                    ["orderDate"] = FormatOptionalDate(e.OrderDate),
                    ["expectedDeliveryDate"] = FormatOptionalDate(e.ExpectedDeliveryDate),
                })));

        builder.Map<PurchaseOrderUpdatedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.PurchaseOrderUpdated,
                AuditCategory.Fact,
                new AuditEntityRef("PurchaseOrder", e.PurchaseOrderId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["supplierId"] = e.SupplierId?.ToString("D"),
                    ["purchaseOrderNumber"] = e.PurchaseOrderNumber,
                    ["lineCount"] = e.LineCount.ToString(CultureInfo.InvariantCulture),
                    ["expectedTotal"] = AuditEventWriter.FormatDecimal(e.ExpectedTotal),
                })));

        builder.Map<PurchaseOrderDeletedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.PurchaseOrderDeleted,
                AuditCategory.Fact,
                new AuditEntityRef("PurchaseOrder", e.PurchaseOrderId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["supplierId"] = e.SupplierId?.ToString("D"),
                    ["purchaseOrderNumber"] = e.PurchaseOrderNumber,
                })));
    }

    private static void ConfigurePurchaseOrderLifecycleEvents(AuditActionMapBuilder builder)
    {
        builder.Map<PurchaseOrderPlacedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.PurchaseOrderPlaced,
                AuditCategory.Fact,
                new AuditEntityRef("PurchaseOrder", e.PurchaseOrderId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["supplierId"] = e.SupplierId.ToString("D"),
                    ["purchaseOrderNumber"] = e.PurchaseOrderNumber,
                    ["lineCount"] = e.LineCount.ToString(CultureInfo.InvariantCulture),
                    ["expectedTotal"] = AuditEventWriter.FormatDecimal(e.ExpectedTotal),
                })));

        builder.Map<PurchaseOrderReceivedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.PurchaseOrderReceived,
                AuditCategory.Fact,
                new AuditEntityRef("PurchaseOrder", e.PurchaseOrderId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["supplierId"] = e.SupplierId?.ToString("D"),
                    ["purchaseOrderNumber"] = e.PurchaseOrderNumber,
                    ["receiptId"] = e.ReceiptId.ToString("D"),
                    ["receiptNumber"] = e.ReceiptNumber,
                    ["status"] = e.Status.ToString(),
                    ["lineCount"] = e.LineCount.ToString(CultureInfo.InvariantCulture),
                    ["totalQuantity"] = AuditEventWriter.FormatDecimal(e.TotalQuantity),
                    ["totalPurchaseCost"] = AuditEventWriter.FormatDecimal(e.TotalPurchaseCost),
                })));

        builder.Map<PurchaseOrderCancelledDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.PurchaseOrderCancelled,
                AuditCategory.Fact,
                new AuditEntityRef("PurchaseOrder", e.PurchaseOrderId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["supplierId"] = e.SupplierId?.ToString("D"),
                    ["purchaseOrderNumber"] = e.PurchaseOrderNumber,
                    ["cancellationReason"] = e.CancellationReason,
                })));

        builder.Map<PurchaseOrderClosedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.PurchaseOrderClosed,
                AuditCategory.Fact,
                new AuditEntityRef("PurchaseOrder", e.PurchaseOrderId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["supplierId"] = e.SupplierId?.ToString("D"),
                    ["purchaseOrderNumber"] = e.PurchaseOrderNumber,
                    ["closeReason"] = e.CloseReason,
                })));
    }

    private static void ConfigureExpenses(AuditActionMapBuilder builder)
    {
        builder.Map<ExpenseRecordedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.ExpenseRecorded,
                AuditCategory.Fact,
                new AuditEntityRef("Expense", e.ExpenseId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["categoryId"] = e.CategoryId.ToString("D"),
                    ["amount"] = AuditEventWriter.FormatDecimal(e.Amount),
                    ["expenseDate"] = FormatDate(e.ExpenseDate),
                    ["treatment"] = e.Treatment.ToString(),
                })));

        builder.Map<ExpenseCorrectedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.ExpenseCorrected,
                AuditCategory.Fact,
                new AuditEntityRef("Expense", e.ExpenseId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["originalExpenseId"] = e.OriginalExpenseId.ToString("D"),
                    ["categoryId"] = e.CategoryId.ToString("D"),
                    ["amount"] = AuditEventWriter.FormatDecimal(e.Amount),
                    ["expenseDate"] = FormatDate(e.ExpenseDate),
                    ["treatment"] = e.Treatment.ToString(),
                })));
    }

    private static string FormatDate(DateOnly value) =>
        value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string? FormatOptionalDate(DateOnly? value) =>
        value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string FormatBool(bool value) => value ? "true" : "false";
}
