using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

public sealed class Item : BaseEntity
{
    public Guid ShopId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string Uom { get; private set; } = string.Empty;
    public string? UnitCode { get; private set; }
    public int QuantityScale { get; private set; }
    public string DocumentUnit => QuantityUnits.DocumentUnitFor(UnitCode, QuantityScale);
    public string Barcode { get; private set; } = string.Empty;
    public bool IsActive { get; private set; }
    public Guid CreatedBy { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public string? HsnCode { get; private set; }
    public decimal DefaultTaxRatePercent { get; private set; }
    public bool DefaultTaxIncluded { get; private set; }
    public GstSupplyClass SupplyClass { get; private set; } = GstSupplyClass.Taxable;
    public int? SalesGstApprovedRevision { get; private set; }
    public DateTimeOffset? SalesGstApprovedAt { get; private set; }
    public Guid? SalesGstApprovedByUserId { get; private set; }
    public uint Version { get; private set; }

    public Inventory? Inventory { get; private set; }
    public ICollection<InventoryBatch> Batches { get; private set; } = [];
    public ICollection<StockTransaction> StockTransactions { get; private set; } = [];

    private Item() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on barcode and name would change exception behavior.
    public static Item Create(
        Guid shopId,
        string name,
        string? description,
        string uom,
        string barcode,
        bool isActive,
        Guid createdBy,
        string? hsnCode = null,
        decimal defaultTaxRatePercent = 0m,
        bool defaultTaxIncluded = false,
        int? quantityScale = null,
        GstSupplyClass supplyClass = GstSupplyClass.Taxable)
    {
        var catalog = QuantityUnits.Resolve(uom);
        if (catalog is null && quantityScale is < 0 or > QuantityUnits.MaxScale)
        {
            throw new ArgumentOutOfRangeException(nameof(quantityScale), quantityScale, "Quantity scale must be between 0 and 3.");
        }

        var item = new Item
        {
            ShopId = shopId,
            Name = name.Trim(),
            Description = NormalizeOptional(description),
            Uom = uom.Trim(),
            Barcode = barcode.Trim(),
            IsActive = isActive,
            CreatedBy = createdBy,
            HsnCode = NormalizeOptional(hsnCode),
            DefaultTaxRatePercent = defaultTaxRatePercent,
            DefaultTaxIncluded = defaultTaxIncluded,
            SupplyClass = supplyClass,
            UnitCode = catalog?.Code,
            QuantityScale = catalog?.Scale ?? quantityScale ?? 0,
        };

        item.AddDomainEvent(new Events.ItemCreatedDomainEvent(item.Id, item.Barcode, item.Name, item.ShopId));

        return item;
    }
#pragma warning restore CA1062
#pragma warning restore IB1004

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on barcode and name would change exception behavior.
    public void Update(
        string name,
        string? description,
        string barcode,
        bool isActive,
        Guid updatedBy,
        string? hsnCode = null,
        decimal defaultTaxRatePercent = 0m,
        bool defaultTaxIncluded = false,
        GstSupplyClass supplyClass = GstSupplyClass.Taxable)
    {
        Name = name.Trim();
        Description = NormalizeOptional(description);
        Barcode = barcode.Trim();
        IsActive = isActive;
        UpdatedBy = updatedBy;
        UpdateTaxDefaults(hsnCode, defaultTaxRatePercent, defaultTaxIncluded, supplyClass);
    }
#pragma warning restore CA1062
#pragma warning restore IB1004

#pragma warning disable CA1062 // An explicit null guard on uom would change exception behavior.
    /// <summary>True when applying this label and scale would change the unit identity or the precision (not just the spelling).</summary>
    public bool WouldChangeUnit(string uom, int? quantityScale)
    {
        var (targetCode, targetScale) = ResolveUnit(uom.Trim(), quantityScale);
        return !IsSameIdentity(uom.Trim(), targetCode) || targetScale != QuantityScale;
    }
#pragma warning restore CA1062

    private (string? Code, int Scale) ResolveUnit(string label, int? quantityScale)
    {
        var catalog = QuantityUnits.Resolve(label);
        if (catalog is null && quantityScale is < 0 or > QuantityUnits.MaxScale)
        {
            throw new ArgumentOutOfRangeException(nameof(quantityScale), quantityScale, "Quantity scale must be between 0 and 3.");
        }

        return (catalog?.Code, catalog?.Scale ?? quantityScale ?? QuantityScale);
    }

    private bool IsSameIdentity(string label, string? targetCode) =>
        targetCode is not null
            ? string.Equals(targetCode, UnitCode, StringComparison.Ordinal)
            : UnitCode is null && string.Equals(label, Uom, StringComparison.OrdinalIgnoreCase);

#pragma warning disable CA1062 // An explicit null guard on history and uom would change exception behavior.
    public ErrorOr<Success> ChangeUnit(string uom, int? quantityScale, ItemStockHistory history)
    {
        var label = uom.Trim();
        var (targetCode, targetScale) = ResolveUnit(label, quantityScale);

        if (IsSameIdentity(label, targetCode) && targetScale == QuantityScale)
        {
            Uom = label;
            return Result.Success;
        }

        if (history.HasMovements)
        {
            return Errors.ItemUnit.ChangeWithHistory;
        }

        Uom = label;
        UnitCode = targetCode;
        QuantityScale = targetScale;
        return Result.Success;
    }
#pragma warning restore CA1062

    public void MarkUpdatedBy(Guid updatedBy)
    {
        UpdatedBy = updatedBy;
    }

    public void UpdateHsnCode(string? hsnCode)
    {
        HsnCode = NormalizeOptional(hsnCode);
    }

    public void UpdateTaxDefaults(
        string? hsnCode,
        decimal defaultTaxRatePercent,
        bool defaultTaxIncluded = false,
        GstSupplyClass? supplyClass = null)
    {
        HsnCode = NormalizeOptional(hsnCode);
        DefaultTaxRatePercent = defaultTaxRatePercent;
        DefaultTaxIncluded = defaultTaxIncluded;
        if (supplyClass.HasValue)
        {
            SupplyClass = supplyClass.Value;
        }
    }

    public void ApproveSalesGst(int conversionRevision, Guid actorUserId, DateTimeOffset approvedAt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(conversionRevision);
        SalesGstApprovedRevision = conversionRevision;
        SalesGstApprovedAt = approvedAt;
        SalesGstApprovedByUserId = actorUserId;
        UpdatedBy = actorUserId;
    }

    public void ClearSalesGstApproval()
    {
        SalesGstApprovedRevision = null;
        SalesGstApprovedAt = null;
        SalesGstApprovedByUserId = null;
    }

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }
}
