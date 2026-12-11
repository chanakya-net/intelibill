using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Entities;

public sealed class PurchaseOrder : BaseEntity
{
    private readonly List<PurchaseOrderLine> _lines = [];
    private readonly List<PurchaseOrderReceipt> _receipts = [];

    public Guid ShopId { get; private set; }
    public Guid? SupplierId { get; private set; }
    public string PurchaseOrderNumber { get; private set; } = string.Empty;
    public DateOnly? OrderDate { get; private set; }
    public DateOnly? ExpectedDeliveryDate { get; private set; }
    public string? SupplierReferenceNumber { get; private set; }
    public string? Notes { get; private set; }
    public string? SupplierName { get; private set; }
    public string? SupplierReference { get; private set; }
    public PurchaseOrderStatus Status { get; private set; }
    public string? CancellationReason { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public Guid? ClosedBy { get; private set; }
    public string? CloseReason { get; private set; }
    public IReadOnlyList<PurchaseOrderLine> Lines => _lines.AsReadOnly();
    public IReadOnlyList<PurchaseOrderReceipt> Receipts => _receipts.AsReadOnly();

    public decimal ExpectedTotal => _lines.Sum(l => l.LineTotal);

    public bool CanDeleteDraft => Status == PurchaseOrderStatus.Draft;

    private PurchaseOrder() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public static PurchaseOrder CreateDraft(
        Guid shopId,
        string purchaseOrderNumber,
        Guid? supplierId,
        DateOnly? orderDate,
        DateOnly? expectedDeliveryDate,
        string? supplierReferenceNumber,
        string? notes,
        string? supplierName = null,
        string? supplierReference = null)
#pragma warning restore IB1004
    {
        var order = new PurchaseOrder
        {
            ShopId = shopId,
            SupplierId = supplierId,
            PurchaseOrderNumber = purchaseOrderNumber,
            OrderDate = orderDate,
            ExpectedDeliveryDate = expectedDeliveryDate,
            SupplierReferenceNumber = NormalizeOptional(supplierReferenceNumber),
            Notes = NormalizeOptional(notes),
            SupplierName = NormalizeOptional(supplierName),
            SupplierReference = NormalizeOptional(supplierReference),
            Status = PurchaseOrderStatus.Draft,
        };
        order.AddDomainEvent(new PurchaseOrderCreatedDomainEvent(
            order.ShopId,
            order.Id,
            order.SupplierId,
            order.PurchaseOrderNumber,
            order.OrderDate,
            order.ExpectedDeliveryDate));
        return order;
    }

#pragma warning disable CA1062 // An explicit null guard on description would change exception behavior.
    public PurchaseOrderLine AddLine(
        Guid itemId,
        string description,
        int expectedQuantity,
        decimal unitCost,
        int receivedQuantity = 0)
    {
        var line = PurchaseOrderLine.Create(Id, itemId, description, expectedQuantity, unitCost, receivedQuantity);
        _lines.Add(line);
        return line;
    }
#pragma warning restore CA1062

    public void UpdateSupplierDetails(string? supplierName, string? supplierReference)
    {
        SupplierName = NormalizeOptional(supplierName);
        SupplierReference = NormalizeOptional(supplierReference);
    }

#pragma warning disable CA1062 // An explicit null guard on lines would change exception behavior.
    public void UpdateDraft(
        Guid? supplierId,
        DateOnly? orderDate,
        DateOnly? expectedDeliveryDate,
        string? supplierReferenceNumber,
        string? notes,
        IReadOnlyList<(Guid ItemId, string Description, int ExpectedQuantity, decimal UnitCost)> lines)
    {
        if (Status != PurchaseOrderStatus.Draft)
        {
            throw new InvalidOperationException("Only draft purchase orders can be updated.");
        }

        SupplierId = supplierId;
        OrderDate = orderDate;
        ExpectedDeliveryDate = expectedDeliveryDate;
        SupplierReferenceNumber = NormalizeOptional(supplierReferenceNumber);
        Notes = NormalizeOptional(notes);

        var requestedItemIds = lines.Select(line => line.ItemId).ToHashSet();
        _lines.RemoveAll(line => !requestedItemIds.Contains(line.ItemId));

        foreach (var line in lines)
        {
            var existingLine = _lines.FirstOrDefault(existing => existing.ItemId == line.ItemId);
            if (existingLine is not null)
            {
                existingLine.Update(line.ItemId, line.Description, line.ExpectedQuantity, line.UnitCost);
                continue;
            }

            AddLine(line.ItemId, line.Description, line.ExpectedQuantity, line.UnitCost);
        }

        AddDomainEvent(new PurchaseOrderUpdatedDomainEvent(
            ShopId,
            Id,
            SupplierId,
            PurchaseOrderNumber,
            _lines.Count,
            ExpectedTotal));
    }
#pragma warning restore CA1062

    public void Place(Guid supplierId)
    {
        if (Status != PurchaseOrderStatus.Draft)
        {
            throw new InvalidOperationException("Only draft purchase orders can be placed.");
        }

        if (_lines.Count == 0)
        {
            throw new InvalidOperationException("Cannot place a purchase order with no lines.");
        }

        SupplierId = supplierId;
        Status = PurchaseOrderStatus.Placed;
        AddDomainEvent(new PurchaseOrderPlacedDomainEvent(
            ShopId,
            Id,
            supplierId,
            PurchaseOrderNumber,
            _lines.Count,
            ExpectedTotal));
    }

    public void Cancel(string reason)
    {
        if (Status != PurchaseOrderStatus.Placed)
        {
            throw new InvalidOperationException("Only placed purchase orders can be cancelled.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new InvalidOperationException("Cancellation reason is required.");
        }

        var totalReceived = _lines.Sum(l => l.ReceivedQuantity);
        if (totalReceived > 0)
        {
            throw new InvalidOperationException("Cannot cancel a purchase order that has received items.");
        }

        CancellationReason = reason.Trim();
        Status = PurchaseOrderStatus.Cancelled;
        AddDomainEvent(new PurchaseOrderCancelledDomainEvent(
            ShopId,
            Id,
            SupplierId,
            PurchaseOrderNumber,
            CancellationReason));
    }

    public void ApplyReceipt(Guid purchaseOrderLineId, int quantity)
    {
        if (Status is not (PurchaseOrderStatus.Placed or PurchaseOrderStatus.PartiallyReceived))
        {
            throw new InvalidOperationException("Only placed purchase orders can be received.");
        }

        var line = _lines.FirstOrDefault(l => l.Id == purchaseOrderLineId)
            ?? throw new InvalidOperationException("Purchase order line was not found.");

        line.ApplyReceipt(quantity);
        Status = _lines.All(l => l.ReceivedQuantity == l.ExpectedQuantity)
            ? PurchaseOrderStatus.Received
            : PurchaseOrderStatus.PartiallyReceived;
    }

    public void Close(Guid closedBy, string reason, DateTimeOffset closedAt)
    {
        if (Status != PurchaseOrderStatus.PartiallyReceived)
        {
            throw new InvalidOperationException("Only partially received purchase orders can be closed.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new InvalidOperationException("Close reason is required.");
        }

        ClosedBy = closedBy;
        ClosedAt = closedAt.ToUniversalTime();
        CloseReason = reason.Trim();
        Status = PurchaseOrderStatus.Closed;
        AddDomainEvent(new PurchaseOrderClosedDomainEvent(
            ShopId,
            Id,
            SupplierId,
            PurchaseOrderNumber,
            CloseReason));
    }

    public void MarkDraftDeleted()
    {
        if (!CanDeleteDraft)
        {
            throw new InvalidOperationException("Only draft purchase orders can be deleted.");
        }

        AddDomainEvent(new PurchaseOrderDeletedDomainEvent(
            ShopId,
            Id,
            SupplierId,
            PurchaseOrderNumber));
    }

#pragma warning disable CA1062 // An explicit null guard on receipt would change exception behavior.
    public void AddReceipt(PurchaseOrderReceipt receipt)
    {
        if (receipt.PurchaseOrderId != Id)
        {
            throw new InvalidOperationException("Receipt belongs to a different purchase order.");
        }

        _receipts.Add(receipt);
        AddDomainEvent(new PurchaseOrderReceivedDomainEvent(
            ShopId,
            Id,
            SupplierId,
            PurchaseOrderNumber,
            receipt.Id,
            receipt.ReceiptNumber,
            Status,
            receipt.Lines.Count,
            receipt.Lines.Sum(line => line.Quantity),
            receipt.Lines.Sum(line => line.TotalPurchaseCost)));
    }
#pragma warning restore CA1062

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }
}
