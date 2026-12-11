using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Entities;

public sealed class InventoryBatch : BaseEntity
{
    public Guid ShopId { get; private set; }
    public Guid ItemId { get; private set; }
    public string BatchNumber { get; private set; } = string.Empty;
    public decimal Quantity { get; private set; }
    public decimal QuarantinedQuantity { get; private set; }
    public decimal UnquarantinedQuantity => Quantity - QuarantinedQuantity;
    public decimal OriginalQuantity { get; private set; }
    public decimal RecoverableTaxPerUnit { get; private set; }
    public decimal CostPrice { get; private set; }
    public decimal Mrp { get; private set; }
    public decimal SalesPrice { get; private set; }
    public decimal TaxRatePercent { get; private set; }
    public bool TaxIncluded { get; private set; }
    public bool PurchaseTaxIncluded { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }
    public DateOnly? ManufacturingDate { get; private set; }
    public Guid? SupplierId { get; private set; }
    public bool IsVoided { get; private set; }
    public Guid CreatedBy { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    /// <summary>
    /// Row version, assigned by the store on every write. A writer holding an older value is refused,
    /// so a count or correction taken against stale stock can never overwrite a newer one.
    /// </summary>
    public uint Version { get; private set; }

    public Item Item { get; private set; } = null!;
    public ICollection<StockTransaction> StockTransactions { get; private set; } = [];

    private InventoryBatch() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public static ErrorOr<InventoryBatch> Create(
        Guid shopId,
        Guid itemId,
        string batchNumber,
        decimal quantity,
        decimal costPrice,
        decimal mrp,
        decimal salesPrice,
        decimal taxRatePercent,
        bool taxIncluded,
        DateOnly? expiryDate,
        DateOnly? manufacturingDate,
        Guid? supplierId,
        Guid createdBy,
        bool purchaseTaxIncluded = false)
#pragma warning restore IB1004
    {
        var validation = ValidateBatch(batchNumber, quantity, salesPrice, mrp, taxRatePercent);
        if (validation.IsError)
        {
            return validation.Errors;
        }

        return new InventoryBatch
        {
            ShopId = shopId,
            ItemId = itemId,
            BatchNumber = batchNumber.Trim(),
            Quantity = quantity,
            OriginalQuantity = quantity,
            CostPrice = costPrice,
            Mrp = mrp,
            SalesPrice = salesPrice,
            TaxRatePercent = taxRatePercent,
            TaxIncluded = taxIncluded,
            PurchaseTaxIncluded = purchaseTaxIncluded,
            ExpiryDate = expiryDate,
            ManufacturingDate = manufacturingDate,
            SupplierId = supplierId,
            IsVoided = false,
            CreatedBy = createdBy,
        };
    }

    public void Void(Guid updatedBy)
    {
        if (QuarantinedQuantity > 0)
        {
            throw new InvalidOperationException("Quarantined stock cannot be voided.");
        }

        var voidedQuantity = Quantity;
        Quantity = 0;
        IsVoided = true;
        UpdatedBy = updatedBy;
        AddDomainEvent(new InventoryBatchVoidedAuditDomainEvent(
            ShopId,
            ItemId,
            Id,
            BatchNumber,
            voidedQuantity));
    }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public ErrorOr<Success> Update(
        string batchNumber,
        decimal quantity,
        decimal costPrice,
        decimal mrp,
        decimal salesPrice,
        decimal taxRatePercent,
        bool taxIncluded,
        DateOnly? expiryDate,
        DateOnly? manufacturingDate,
        Guid? supplierId,
        Guid updatedBy,
        bool purchaseTaxIncluded = false)
#pragma warning restore IB1004
    {
        var validation = ValidateBatch(batchNumber, quantity, salesPrice, mrp, taxRatePercent);
        if (validation.IsError)
        {
            return validation.Errors;
        }

        if (quantity < QuarantinedQuantity)
        {
            return Error.Conflict("Expiry.QuarantineProtected", "Physical count cannot be below quarantine.");
        }

        BatchNumber = batchNumber.Trim();
        Quantity = quantity;
        CostPrice = costPrice;
        Mrp = mrp;
        SalesPrice = salesPrice;
        TaxRatePercent = taxRatePercent;
        TaxIncluded = taxIncluded;
        PurchaseTaxIncluded = purchaseTaxIncluded;
        ExpiryDate = expiryDate;
        ManufacturingDate = manufacturingDate;
        SupplierId = supplierId;
        UpdatedBy = updatedBy;

        return Result.Success;
    }

    /// <summary>
    /// Changes the retail terms and lot details of this batch in place. Quantity, cost, supplier
    /// and identity are untouched: the lot, its stock and its receipt payable stay what they were.
    /// </summary>
    public ErrorOr<Success> ReviseRetailTerms(
        string batchNumber,
        (decimal Mrp, decimal SalesPrice) prices,
        (decimal TaxRatePercent, bool TaxIncluded) tax,
        (DateOnly? ExpiryDate, DateOnly? ManufacturingDate) dates,
        Guid updatedBy)
    {
        var (mrp, salesPrice) = prices;
        var (taxRatePercent, taxIncluded) = tax;
        var (expiryDate, manufacturingDate) = dates;
        if (IsVoided)
        {
            return Error.Validation("InventoryBatch.Voided", "A voided batch cannot be revised.");
        }

        if (mrp < 0 || salesPrice < 0)
        {
            return Error.Validation("InventoryBatch.PriceNegative", "Prices cannot be negative.");
        }

        var validation = ValidateBatch(batchNumber, Quantity, salesPrice, mrp, taxRatePercent);
        if (validation.IsError)
        {
            return validation.Errors;
        }

        BatchNumber = batchNumber.Trim();
        Mrp = mrp;
        SalesPrice = salesPrice;
        TaxRatePercent = taxRatePercent;
        TaxIncluded = taxIncluded;
        ExpiryDate = expiryDate;
        ManufacturingDate = manufacturingDate;
        UpdatedBy = updatedBy;

        return Result.Success;
    }

    public ErrorOr<Success> AddQuantity(decimal quantityToAdd, Guid updatedBy)
    {
        if (quantityToAdd <= 0)
        {
            return Error.Validation("InventoryBatch.QuantityAdditionInvalid", "Quantity to add must be greater than zero.");
        }

        Quantity += quantityToAdd;
        UpdatedBy = updatedBy;

        return Result.Success;
    }

    public ErrorOr<Success> SubtractQuantity(decimal quantityToSubtract, Guid updatedBy)
    {
        if (quantityToSubtract <= 0)
        {
            return Error.Validation("InventoryBatch.QuantitySubtractionInvalid", "Quantity to subtract must be greater than zero.");
        }

        if (quantityToSubtract > UnquarantinedQuantity)
        {
            return Error.Validation("InventoryBatch.InsufficientStock", "Insufficient stock in batch.");
        }

        Quantity -= quantityToSubtract;
        UpdatedBy = updatedBy;

        return Result.Success;
    }

    public ErrorOr<Success> RestoreQuarantine(decimal quantity, Guid actor)
    {
        if (quantity <= 0 || IsVoided)
        {
            return Error.Conflict("Expiry.RestorationInvalid", "A positive restoration needs a live batch.");
        }

        Quantity += quantity;
        QuarantinedQuantity += quantity;
        UpdatedBy = actor;
        return Result.Success;
    }
    public ErrorOr<Success> ReleaseQuarantine(decimal quantity, Guid actor)
    {
        if (quantity <= 0 || quantity > QuarantinedQuantity)
        {
            return Error.Conflict("Expiry.QuarantineInsufficient", "Not enough quarantined stock.");
        }

        QuarantinedQuantity -= quantity;
        UpdatedBy = actor;
        return Result.Success;
    }
    public ErrorOr<Success> DisposeQuarantine(decimal quantity, Guid actor)
    {
        var released = ReleaseQuarantine(quantity, actor);
        if (released.IsError)
        {
            return released.Errors;
        }

        Quantity -= quantity;
        return Result.Success;
    }
    public void MarkUpdatedBy(Guid updatedBy)
    {
        UpdatedBy = updatedBy;
    }

    public void AssignSupplier(Guid supplierId, Guid updatedBy)
    {
        var previousSupplierId = SupplierId;
        SupplierId = supplierId;
        UpdatedBy = updatedBy;
        AddDomainEvent(new InventoryBatchSupplierReassignedDomainEvent(
            ShopId,
            ItemId,
            Id,
            BatchNumber,
            previousSupplierId,
            supplierId));
    }

    public decimal GetTaxAmountPerUnit()
    {
        return SalesPrice * (TaxRatePercent / 100m);
    }

    public decimal GetProfitCostPrice() => Math.Max(0m, CostPrice - RecoverableTaxPerUnit);

    public void SetRecoverableTaxPerUnit(decimal amount, Guid actor)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        RecoverableTaxPerUnit = PurchaseTaxIncluded ? decimal.Round(amount, 4, MidpointRounding.AwayFromZero) : 0m;
        MarkUpdatedBy(actor);
    }

    private static ErrorOr<Success> ValidateBatch(
        string batchNumber,
        decimal quantity,
        decimal salesPrice,
        decimal mrp,
        decimal taxRatePercent)
    {
        if (string.IsNullOrWhiteSpace(batchNumber))
        {
            return Error.Validation("InventoryBatch.BatchNumberRequired", "Batch number is required.");
        }

        if (quantity < 0)
        {
            return Error.Validation("InventoryBatch.QuantityNegative", "Quantity cannot be negative.");
        }

        if (taxRatePercent < 0 || taxRatePercent > 100)
        {
            return Error.Validation("InventoryBatch.TaxRateOutOfRange", "Tax rate must be between 0 and 100.");
        }

        if (salesPrice > mrp)
        {
            return Error.Validation("InventoryBatch.SaleAboveMrp", "Sales price cannot exceed MRP.");
        }

        return Result.Success;
    }
}
