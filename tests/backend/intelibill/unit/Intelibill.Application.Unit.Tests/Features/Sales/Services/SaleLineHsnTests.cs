using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Services;

public class SaleLineHsnTests
{
    [Fact]
    public void MasterOf_NormalizesItemOrServiceMasterHsn()
    {
        var item = Item.Create(Guid.NewGuid(), "Laptop", null, "pcs", "BC-1", true, Guid.NewGuid(), hsnCode: " 8471 ");
        var batch = MakeBatch(item);
        var goodsLine = new ValidatedSaleLine(
            new RecordSaleItemCommand("BC-1", "B1", "Laptop", 1m, 50m, 100m, 100m, 18m, false, batch.Id, HsnCode: null),
            item,
            batch,
            false);

        Assert.Equal("8471", SaleLineHsn.MasterOf(goodsLine));

        var service = Service.Create(
            Guid.NewGuid(), "SRV-1", "Repair", null, 100m, " 998719 ", 18m, false, true, Guid.NewGuid());
        var serviceLine = new ValidatedSaleLine(
            new RecordSaleItemCommand(
                "SRV-1", string.Empty, "Repair", 1m, 0m, 100m, 100m, 18m, false, Guid.Empty,
                HsnCode: null, LineType: SaleLineType.Service, ServiceId: service.Id),
            SaleLineType.Service,
            null,
            null,
            null,
            service,
            false);

        Assert.Equal("998719", SaleLineHsn.MasterOf(serviceLine));
    }

    [Fact]
    public void CheckClientAgrees_AllowsBlankOrMatchingHsn_AndRefusesMismatch()
    {
        var item = Item.Create(Guid.NewGuid(), "Laptop", null, "pcs", "BC-1", true, Guid.NewGuid(), hsnCode: "8471");
        var batch = MakeBatch(item);

        var blank = new ValidatedSaleLine(
            new RecordSaleItemCommand("BC-1", "B1", "Laptop", 1m, 50m, 100m, 100m, 18m, false, batch.Id, HsnCode: "  "),
            item,
            batch,
            false);
        Assert.False(SaleLineHsn.CheckClientAgrees([blank]).IsError);

        var matching = new ValidatedSaleLine(
            new RecordSaleItemCommand("BC-1", "B1", "Laptop", 1m, 50m, 100m, 100m, 18m, false, batch.Id, HsnCode: " 8471 "),
            item,
            batch,
            false);
        Assert.False(SaleLineHsn.CheckClientAgrees([matching]).IsError);

        var mismatched = new ValidatedSaleLine(
            new RecordSaleItemCommand("BC-1", "B1", "Laptop", 1m, 50m, 100m, 100m, 18m, false, batch.Id, HsnCode: "9999"),
            item,
            batch,
            false);
        var mismatchResult = SaleLineHsn.CheckClientAgrees([matching, mismatched]);
        Assert.Equal(Errors.Sale.HsnCodeMismatch.Code, mismatchResult.FirstError.Code);
#pragma warning disable xUnit2032 // Keep the original assertion and its failure diagnostics.
        var affected = Assert.IsAssignableFrom<IReadOnlyList<AffectedSaleLine>>(
#pragma warning restore xUnit2032
            mismatchResult.FirstError.Metadata?[ErrorLineMetadata.Key]);
        Assert.Equal([new AffectedSaleLine(2, "Laptop", "BC-1")], affected);
    }

    [Fact]
    public void AddOfflineMismatchWarnings_WarnsOnlyWhenDeviceHsnDiffersFromMaster()
    {
        var item = Item.Create(Guid.NewGuid(), "Laptop", null, "pcs", "BC-1", true, Guid.NewGuid(), hsnCode: "847130");
        var batch = MakeBatch(item);

        var matching = new ValidatedSaleLine(
            new RecordSaleItemCommand("BC-1", "B1", "Laptop", 1m, 50m, 100m, 100m, 18m, false, batch.Id, HsnCode: "847130"),
            item,
            batch,
            false);
        var noWarnings = new List<string>();
        SaleLineHsn.AddOfflineMismatchWarnings([matching], noWarnings);
        Assert.Empty(noWarnings);

        var outdated = new ValidatedSaleLine(
            new RecordSaleItemCommand("BC-1", "B1", "Laptop", 1m, 50m, 100m, 100m, 18m, false, batch.Id, HsnCode: "8471"),
            item,
            batch,
            false);
        var warnings = new List<string>();
        SaleLineHsn.AddOfflineMismatchWarnings([outdated], warnings);
        Assert.Equal([SaleLineHsn.OfflineMismatchWarning], warnings);
    }

    private static InventoryBatch MakeBatch(Item item) =>
        InventoryBatch.Create(
            item.ShopId,
            item.Id,
            "B1",
            quantity: 10m,
            costPrice: 50m,
            mrp: 100m,
            salesPrice: 100m,
            taxRatePercent: 18m,
            taxIncluded: false,
            purchaseTaxIncluded: false,
            expiryDate: null,
            manufacturingDate: null,
            supplierId: null,
            createdBy: Guid.NewGuid()).Value;
}
