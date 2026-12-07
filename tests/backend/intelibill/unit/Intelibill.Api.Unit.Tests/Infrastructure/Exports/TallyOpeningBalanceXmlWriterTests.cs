using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Services.Exports;
using Xunit;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

public sealed class TallyOpeningBalanceXmlWriterTests
{
    [Fact]
    public void OpeningFilePreservesBillDatesAndSignsAndSumsPhysicalStock()
    {
        var day = new DateOnly(2026, 12, 10);
        var customerId = Guid.Parse("ba6c3807-0000-4000-8000-000000000001");
        var supplierId = Guid.Parse("ba6c3807-0000-4000-8000-000000000002");
        var bankId = Guid.Parse("ba6c3807-0000-4000-8000-000000000003");
        var itemId = Guid.Parse("ba6c3807-0000-4000-8000-000000000004");
        var batchId = Guid.Parse("ba6c3807-0000-4000-8000-000000000005");
        var item = new TallyStockMaster(itemId, "Rice", "KG", 3, "1006", 5m, GstSupplyClass.Taxable);
        var opening = new TallyOpeningBalances(
            day,
            [
                new("Customer", customerId, "Asha", null, null, null, 35m, [new("INV-77", day.AddDays(-3), 35m)]),
                new("Supplier", supplierId, "Muthu", null, null, null, -48m, [new("BILL-05", day.AddDays(-5), -48m)]),
            ],
            300m,
            [new(bankId, "SBI 1122")],
            [new(item, batchId, 1.25m, 80.39m, 100.49m)]);
        var resolver = new TallyLedgerResolver(new TallyProfileDto("Retail", "ItemInvoice", "CashLedger", "Single",
            "Main Location", new Dictionary<string, string>(), 1, []), []);

        var xml = TallyOpeningBalanceXmlWriter.ToXml(opening, resolver);
        var ledgerAmounts = xml.Descendants("LEDGER")
            .ToDictionary(x => x.Attribute("NAME")!.Value, x => x.Element("OPENINGBALANCE")!.Value);
        var references = xml.Descendants("BILLALLOCATIONS.LIST").ToDictionary(x => x.Element("NAME")!.Value);
        var stock = Assert.Single(xml.Descendants("STOCKITEM"));

        Assert.Equal("-300.00", ledgerAmounts["Cash"]);
        Assert.Equal("0.00", ledgerAmounts["SBI 1122"]);
        Assert.Equal("20261207", references["INV-77"].Element("BILLDATE")?.Value);
        Assert.Equal("-35.00", references["INV-77"].Element("OPENINGBALANCE")?.Value);
        Assert.Equal("48.00", references["BILL-05"].Element("OPENINGBALANCE")?.Value);
        var unit = Assert.Single(xml.Descendants("UNIT"));
        Assert.Equal("Yes", unit.Element("ISSIMPLEUNIT")?.Value);
        Assert.Equal("3", unit.Element("DECIMALPLACES")?.Value);
        Assert.Equal("-100.49", stock.Element("OPENINGVALUE")?.Value);
        Assert.Equal("-100.49", stock.Element("BATCHALLOCATIONS.LIST")?.Element("OPENINGVALUE")?.Value);
        Assert.Equal("1.250 KGS", stock.Element("BATCHALLOCATIONS.LIST")?.Element("OPENINGBALANCE")?.Value);
    }
}
