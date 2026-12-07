using System.Xml.Linq;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Infrastructure.Services.Exports;
using Xunit;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

public sealed class TallyInventoryVoucherXmlWriterTests
{
    [Fact]
    public void ItemInvoicePostsGoodsOnceAndRetainsServiceAmount()
    {
        var day = new DateOnly(2026, 12, 1);
        var voucher = new AccountingVoucher(
            "sale-id", "INV-12", "Sales", day, "INV-12", day, null,
            [new("Cash", 130m, true), new("Sales", 130m, false)])
        {
            PartyLedger = "Cash",
            Inventory = [new("Rice", "Lot 2", "KGS", 3, 1.25m, 80m, 100m, false, "Sales", false)]
        };

        var xml = TallyInventoryVoucherXmlWriter.ToXml(voucher, "Main Location");
        var stock = Assert.Single(xml.Elements("ALLINVENTORYENTRIES.LIST"));
        var batch = Assert.Single(stock.Elements("BATCHALLOCATIONS.LIST"));
        var account = Assert.Single(stock.Elements("ACCOUNTINGALLOCATIONS.LIST"));

        Assert.Equal("Invoice Voucher View", xml.Attribute("OBJVIEW")?.Value);
        Assert.Equal("1.250 KGS", batch.Element("ACTUALQTY")?.Value);
        Assert.Equal("100.00", account.Element("AMOUNT")?.Value);
        Assert.Equal("Sales", account.Element("LEDGERNAME")?.Value);
        Assert.Equal(
            ["-130.00", "30.00"],
            xml.Elements("LEDGERENTRIES.LIST").Select(Amount).ToArray());
    }

    [Fact]
    public void StockJournalKeepsFreeQuantityWithNoLedgerPostings()
    {
        var day = new DateOnly(2026, 12, 1);
        var voucher = new AccountingVoucher("stock-id", "ADJ-12", "Stock Journal", day, "ADJ-12", day, null, [])
        {
            Inventory = [new("Rice", "Lot 2", "KGS", 3, 0.2m, 0m, 0m, false, null, false)]
        };

        var xml = TallyInventoryVoucherXmlWriter.ToXml(voucher, "Warehouse");
        var stock = Assert.Single(xml.Elements("INVENTORYENTRIESOUT.LIST"));
        var batch = Assert.Single(stock.Elements("BATCHALLOCATIONS.LIST"));

        Assert.Equal("0.200 KGS", stock.Element("ACTUALQTY")?.Value);
        Assert.Equal("Warehouse", batch.Element("GODOWNNAME")?.Value);
        Assert.Empty(xml.Descendants("ACCOUNTINGALLOCATIONS.LIST"));
        Assert.Empty(xml.Descendants("ALLLEDGERENTRIES.LIST"));
    }

    [Fact]
    public void StockJournalRecordsInwardValueWithTheTallyDebitSign()
    {
        var day = new DateOnly(2026, 12, 1);
        var voucher = new AccountingVoucher("stock-id", "ADJ-12", "Stock Journal", day, "ADJ-12", day, null, [])
        {
            Inventory = [new("Rice", "Lot 2", "KGS", 3, 0.2m, 80m, 16m, true, null, false)]
        };

        var xml = TallyInventoryVoucherXmlWriter.ToXml(voucher, "Warehouse");
        var stock = Assert.Single(xml.Elements("INVENTORYENTRIESIN.LIST"));

        Assert.Equal("-16.00", stock.Element("AMOUNT")?.Value);
        Assert.Equal("-16.00", stock.Element("BATCHALLOCATIONS.LIST")?.Element("AMOUNT")?.Value);
        Assert.Equal("0.200 KGS", stock.Element("ACTUALQTY")?.Value);
    }

    private static string? Amount(XElement line) => line.Element("AMOUNT")?.Value;
}
