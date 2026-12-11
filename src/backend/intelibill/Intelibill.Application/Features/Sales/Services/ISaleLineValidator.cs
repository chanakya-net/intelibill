using ErrorOr;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Sales.Services;

public sealed record ValidatedSaleLine(
    RecordSaleItemCommand Command,
    SaleLineType LineType,
    Item? Item,
    InventoryBatch? Batch,
    Domain.Entities.Inventory? Inventory,
    Service? Service,
    bool HasPriceMismatch)
{
    public ValidatedSaleLine(
        RecordSaleItemCommand Command,
        Item Item,
        InventoryBatch Batch,
        bool HasPriceMismatch)
        : this(Command, SaleLineType.Goods, Item, Batch, null, null, HasPriceMismatch)
    {
    }

    public ValidatedSaleLine(
        RecordSaleItemCommand Command,
        Item Item,
        InventoryBatch Batch,
        Domain.Entities.Inventory Inventory,
        bool HasPriceMismatch)
        : this(Command, SaleLineType.Goods, Item, Batch, Inventory, null, HasPriceMismatch)
    {
    }
}

public static class ValidatedSaleLines
{
    /// <summary>The printed unit of each goods item sold, by item id, for the issued document.</summary>
    public static IReadOnlyDictionary<Guid, string> DocumentUnitsOf(IEnumerable<ValidatedSaleLine> lines) =>
        lines
            .Where(l => l.LineType == SaleLineType.Goods && l.Item is not null)
            .GroupBy(l => l.Item!.Id)
            .ToDictionary(g => g.Key, g => g.First().Item!.DocumentUnit);

#pragma warning disable CA1062 // An explicit null guard on lines would change exception behavior.
    /// <summary>The GST supply class of each item or service sold, by item or service id.</summary>
    public static IReadOnlyDictionary<Guid, GstSupplyClass> SupplyClassesOf(IEnumerable<ValidatedSaleLine> lines)
    {
        var classes = new Dictionary<Guid, GstSupplyClass>();
        foreach (var line in lines)
        {
            if (line.LineType == SaleLineType.Goods && line.Item is not null)
            {
                classes[line.Item.Id] = line.Item.SupplyClass;
            }
            else if (line.LineType == SaleLineType.Service && line.Service is not null)
            {
                classes[line.Service.Id] = line.Service.SupplyClass;
            }
        }

        return classes;
    }
#pragma warning restore CA1062
}

public sealed record SaleLineValidationResult(
    IReadOnlyList<ValidatedSaleLine> Lines,
    IReadOnlyDictionary<Guid, string> ItemNameById);

public interface ISaleLineValidator
{
    Task<ErrorOr<SaleLineValidationResult>> ValidateLinesAsync(
        Guid shopId,
        IReadOnlyList<RecordSaleItemCommand> items,
        List<string> warnings,
        CancellationToken cancellationToken,
        bool allowInsufficientStock = false,
        SalesGstMode mode = SalesGstMode.Undeclared);
}
