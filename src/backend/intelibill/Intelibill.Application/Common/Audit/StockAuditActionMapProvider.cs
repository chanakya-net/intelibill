using System.Globalization;
using Intelibill.Domain.Events;

namespace Intelibill.Application.Common.Audit;

public sealed class StockAuditActionMapProvider : IAuditDomainEventMapProvider
{
#pragma warning disable CA1062 // An explicit null guard on builder would change exception behavior.
    public void Configure(AuditActionMapBuilder builder)
    {
        ConfigureAdjustmentsAndCounts(builder);
        ConfigureBatchDispositionsAndRevisions(builder);
        ConfigureBatchLifecycle(builder);
    }
#pragma warning restore CA1062

    private static void ConfigureAdjustmentsAndCounts(AuditActionMapBuilder builder)
    {
        builder.Map<InventoryAdjustmentRecordedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.InventoryAdjustmentRecorded,
                AuditCategory.Fact,
                new AuditEntityRef("InventoryAdjustment", e.AdjustmentId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["itemId"] = e.ItemId.ToString("D"),
                    ["batchId"] = e.InventoryBatchId.ToString("D"),
                    ["adjustmentNumber"] = e.AdjustmentNumber,
                    ["direction"] = e.Direction.ToString(),
                    ["reason"] = e.Reason.ToString(),
                    ["quantity"] = AuditEventWriter.FormatDecimal(e.Quantity),
                    ["unitCost"] = AuditEventWriter.FormatDecimal(e.UnitCost),
                    ["costImpact"] = AuditEventWriter.FormatDecimal(e.CostImpact),
                    ["batchQuantityBefore"] = AuditEventWriter.FormatDecimal(e.BatchQuantityBefore),
                    ["batchQuantityAfter"] = AuditEventWriter.FormatDecimal(e.BatchQuantityAfter),
                })));

        builder.Map<InventoryAdjustmentVoidedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.InventoryAdjustmentVoided,
                AuditCategory.Fact,
                new AuditEntityRef("InventoryAdjustment", e.AdjustmentId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["itemId"] = e.ItemId.ToString("D"),
                    ["batchId"] = e.InventoryBatchId.ToString("D"),
                    ["adjustmentNumber"] = e.AdjustmentNumber,
                    ["direction"] = e.Direction.ToString(),
                    ["quantity"] = AuditEventWriter.FormatDecimal(e.Quantity),
                    ["voidReason"] = e.VoidReason,
                })));

        builder.Map<StockCountRecordedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.StockCountRecorded,
                AuditCategory.Fact,
                new AuditEntityRef("StockCount", e.StockCountId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["itemId"] = e.ItemId.ToString("D"),
                    ["batchId"] = e.InventoryBatchId.ToString("D"),
                    ["observedQuantity"] = AuditEventWriter.FormatDecimal(e.ObservedQuantity),
                    ["countedQuantity"] = AuditEventWriter.FormatDecimal(e.CountedQuantity),
                    ["delta"] = AuditEventWriter.FormatDecimal(e.Delta),
                    ["inventoryAdjustmentId"] = e.InventoryAdjustmentId?.ToString("D"),
                    ["reason"] = e.Reason,
                })));
    }

    private static void ConfigureBatchDispositionsAndRevisions(AuditActionMapBuilder builder)
    {
        builder.Map<BatchDispositionRecordedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.BatchDispositionRecorded,
                AuditCategory.Fact,
                new AuditEntityRef("BatchDispositionChange", e.DispositionChangeId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["itemId"] = e.ItemId.ToString("D"),
                    ["batchId"] = e.InventoryBatchId.ToString("D"),
                    ["rootChangeId"] = e.RootChangeId?.ToString("D"),
                    ["dispositionAction"] = e.DispositionAction,
                    ["quantity"] = AuditEventWriter.FormatDecimal(e.Quantity),
                    ["sourceKind"] = e.SourceKind,
                    ["sourceId"] = e.SourceId.ToString("D"),
                    ["reasonCode"] = e.ReasonCode,
                    ["businessDate"] = FormatDate(e.BusinessDate),
                    ["inventoryAdjustmentId"] = e.InventoryAdjustmentId?.ToString("D"),
                })));

        builder.Map<BatchPriceRevisedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.InventoryBatchPricingChanged,
                AuditCategory.Fact,
                new AuditEntityRef("InventoryBatch", e.BatchId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["itemId"] = e.ItemId.ToString("D"),
                    ["batchNumber"] = e.BatchNumber,
                    ["previousMrp"] = AuditEventWriter.FormatDecimal(e.PreviousMrp),
                    ["newMrp"] = AuditEventWriter.FormatDecimal(e.NewMrp),
                    ["previousSalesPrice"] = AuditEventWriter.FormatDecimal(e.PreviousSalesPrice),
                    ["newSalesPrice"] = AuditEventWriter.FormatDecimal(e.NewSalesPrice),
                    ["previousTaxRatePercent"] = AuditEventWriter.FormatDecimal(e.PreviousTaxRatePercent),
                    ["newTaxRatePercent"] = AuditEventWriter.FormatDecimal(e.NewTaxRatePercent),
                    ["previousTaxIncluded"] = FormatBool(e.PreviousTaxIncluded),
                    ["newTaxIncluded"] = FormatBool(e.NewTaxIncluded),
                })));

        builder.Map<BatchExpiryRevisedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.InventoryBatchExpiryRevised,
                AuditCategory.Fact,
                new AuditEntityRef("InventoryBatch", e.BatchId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["itemId"] = e.ItemId.ToString("D"),
                    ["batchNumber"] = e.BatchNumber,
                    ["previousExpiryDate"] = FormatOptionalDate(e.PreviousExpiryDate),
                    ["newExpiryDate"] = FormatOptionalDate(e.NewExpiryDate),
                    ["previousManufacturingDate"] = FormatOptionalDate(e.PreviousManufacturingDate),
                    ["newManufacturingDate"] = FormatOptionalDate(e.NewManufacturingDate),
                    ["reason"] = e.Reason,
                })));
    }

    private static void ConfigureBatchLifecycle(AuditActionMapBuilder builder)
    {
        builder.Map<InventoryBatchPricingChangedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.InventoryBatchPricingChanged,
                AuditCategory.Fact,
                new AuditEntityRef("InventoryBatch", e.BatchId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["itemId"] = e.ItemId.ToString("D"),
                    ["batchId"] = e.BatchId.ToString("D"),
                })));

        builder.Map<InventoryBatchVoidedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.InventoryBatchVoided,
                AuditCategory.Fact,
                new AuditEntityRef("InventoryBatch", e.BatchId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["itemId"] = e.ItemId.ToString("D"),
                    ["batchId"] = e.BatchId.ToString("D"),
                })));

        builder.Map<InventoryBatchVoidedAuditDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.InventoryBatchVoided,
                AuditCategory.Fact,
                new AuditEntityRef("InventoryBatch", e.BatchId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["itemId"] = e.ItemId.ToString("D"),
                    ["batchNumber"] = e.BatchNumber,
                    ["voidedQuantity"] = AuditEventWriter.FormatDecimal(e.VoidedQuantity),
                })));

        builder.Map<InventoryBatchSupplierReassignedDomainEvent>(e => new AuditMappedEvent(
            new StagedAuditEvent(
                e.ShopId,
                AuditActions.InventoryBatchSupplierReassigned,
                AuditCategory.Fact,
                new AuditEntityRef("InventoryBatch", e.BatchId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["itemId"] = e.ItemId.ToString("D"),
                    ["batchNumber"] = e.BatchNumber,
                    ["previousSupplierId"] = e.PreviousSupplierId?.ToString("D"),
                    ["newSupplierId"] = e.NewSupplierId.ToString("D"),
                })));
    }

    private static string FormatDate(DateOnly value) =>
        value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string? FormatOptionalDate(DateOnly? value) =>
        value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string FormatBool(bool value) => value ? "true" : "false";
}
