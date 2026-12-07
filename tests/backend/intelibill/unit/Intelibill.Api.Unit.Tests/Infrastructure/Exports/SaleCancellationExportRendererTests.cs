using ClosedXML.Excel;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Services.Exports;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

public sealed class SaleCancellationExportRendererTests
{
    private static readonly DateTimeOffset SoldAt = new(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CancelledAt = SoldAt.AddDays(1);
    private static readonly DateOnly SoldOn = new(2026, 11, 8);
    private static readonly DateOnly CancelledOn = new(2026, 11, 9);

    private static SalesExportDatasetDto Dataset() =>
        new(new("Current shop", "Address", null, "Owner", CancelledAt, CancelledOn, CancelledOn, SalesExportLevel.Summary),
            [], [], [new(0m, 0m, 0m, 0m, 0m) { CancellationTaxableAmount = 200m }], [])
        {
            CancellationAdjustments = [Cancellation(Guid.NewGuid())],
        };

    private static SaleCancellationAdjustmentEntry Cancellation(Guid saleId) =>
        new(Guid.NewGuid(), saleId, "SC-FROZEN", "A/2627/000001", SoldOn, CancelledOn, CancelledAt, "Asia/Kolkata",
            "Mistaken entry", "receipt-cash-due/1",
            new("Frozen seller", "Frozen shop", "Original address", "29", "Karnataka", null, TaxRegime.Unregistered),
            new("Frozen buyer", null, null, null, null, null), 200m, 200m, 120m, 120m, 120m, 80m, []);

    [Fact]
    public void Tally_CancellationOnlyPeriod_IsBalancedJournalWithOriginalReferencesAndBuyer()
    {
        var partyId = Guid.Parse("BCDE0000-0000-4000-8000-000000000001");
        var sale = TestSales.Create(Guid.NewGuid(), "A/2627/000001", partyId, "Frozen buyer", null,
            PaymentMethod.Cash, SoldAt, 80m, 120m, 200m, 0m, []);
        var resolver = new TallyLedgerResolver(new TallyProfileDto("Shop", "AccountsOnly", "CashLedger", "Single",
            "Main Location", new Dictionary<string, string>(), 1, []), []);
        var entry = Cancellation(sale.Id);

        var journal = TallySalesVoucherBuilder.Cancellation(entry, sale, resolver);
        Assert.False(new AccountingVoucherValidator().Validate(journal).IsError);
        var voucher = TallyVoucherXmlWriter.ToXml(journal);

        Assert.Equal(entry.CancellationId.ToString("D"), voucher.Attribute("REMOTEID")?.Value);
        Assert.Equal("Journal", voucher.Attribute("VCHTYPE")?.Value);
        Assert.Equal("SC-FROZEN", voucher.Element("VOUCHERNUMBER")?.Value);
        Assert.Equal("20261109", voucher.Element("DATE")?.Value);
        Assert.Equal("A/2627/000001", voucher.Element("REFERENCE")?.Value);
        Assert.Equal("20261108", voucher.Element("REFERENCEDATE")?.Value);
        Assert.Equal("Frozen buyer (BCDE)", voucher.Element("PARTYLEDGERNAME")?.Value);

        Assert.Equal(
            [("Frozen buyer (BCDE)", 120m, false), ("Sales", 200m, true), ("Cash", 80m, false)],
            TallyImportXml.ReadVoucherLines(voucher));
        var party = voucher.Elements("ALLLEDGERENTRIES.LIST").First();
        Assert.Equal("Yes", party.Element("ISPARTYLEDGER")?.Value);
        TallySalesVoucherExportTests.AssertBill(party, "A/2627/000001", "Agst Ref", "120.00");
        Assert.Contains(resolver.Masters, master => master.Name == "Frozen buyer (BCDE)" && master.Group == "Sundry Debtors");
    }

    [Fact]
    public async Task Excel_CancellationOnlyPeriod_ShowsDedicatedReversalAndNegativeNetWithoutReturnAmount()
    {
        var result = await new SalesExcelExportRenderer().RenderAsync(Dataset(), CancellationToken.None);
        using var workbook = new XLWorkbook(new MemoryStream(result.Content));
        Assert.True(workbook.Worksheets.Contains("Sale Cancellations"));
        var sheet = workbook.Worksheet("Sales Summary");
        var total = sheet.CellsUsed().Single(c => c.GetString() == "TOTALS").Address.RowNumber;
        var header = sheet.CellsUsed().Single(c => c.GetString() == "Net Sales Amount");
        Assert.Equal(-200m, sheet.Cell(total, header.Address.ColumnNumber).GetValue<decimal>());
        var returned = sheet.CellsUsed().Single(c => c.GetString() == "Return Amount");
        Assert.Equal(0m, sheet.Cell(total, returned.Address.ColumnNumber).GetValue<decimal>());
    }

    [Fact]
    public async Task Pdf_CancellationOnlyPeriod_SubtractsDatedRevenueAndRenders()
    {
        Assert.Equal(-200m, SalesPdfDocument.SummarizeReturns(Dataset()).NetSales);
        var result = await new SalesPdfExportRenderer().RenderAsync(Dataset(), CancellationToken.None);
        Assert.True(result.Content.AsSpan(0, 5).SequenceEqual("%PDF-"u8));
    }
}
