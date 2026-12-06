using System.Xml.Linq;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Services.Exports;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

public sealed class SalesTallyGoldenTests
{
    private static readonly DateOnly DayOne = new(2026, 11, 1);
    private static readonly DateOnly DayTwo = new(2026, 11, 2);
    private static readonly DateTimeOffset DayOneUtc = new(2026, 11, 1, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset DayTwoUtc = new(2026, 11, 2, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset GeneratedAt = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);

    private static readonly Guid SaleTv1Id = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid SaleTv2Id = Guid.Parse("10000000-0000-4000-8000-000000000002");
    private static readonly Guid SaleTv3Id = Guid.Parse("10000000-0000-4000-8000-000000000003");
    private static readonly Guid SaleTv4Id = Guid.Parse("10000000-0000-4000-8000-000000000004");
    private static readonly Guid SaleTv5Id = Guid.Parse("10000000-0000-4000-8000-000000000005");
    private static readonly Guid ReturnTv6Id = Guid.Parse("20000000-0000-4000-8000-000000000006");
    private static readonly Guid ReturnTv7Id = Guid.Parse("20000000-0000-4000-8000-000000000007");
    private static readonly Guid CancellationTv9Id = Guid.Parse("30000000-0000-4000-8000-000000000009");
    private static readonly Guid CancelledSaleId = Guid.Parse("10000000-0000-4000-8000-000000000009");
    private static readonly Guid StoreCreditId = Guid.Parse("40000000-0000-4000-8000-000000000007");

    private static SalesTallyXmlExportRenderer CreateSut() => new(new AccountingVoucherValidator());

    [Fact]
    public async Task RenderAsync_QaSampleDataset_MatchesCommittedGoldenMastersAndVouchers()
    {
        var sut = CreateSut();
        var dataset = BuildQaSampleDataset();
        var options = new TallyExportOptions("Intelibill QA");

        var result = await sut.RenderAsync(dataset, options, CancellationToken.None);

        Assert.False(result.IsError, result.IsError ? result.FirstError.Description : null);
        var actual = TallyImportXml.ReadPackage(result.Value.Content);

        var expectedMasters = LoadGolden("qa-sample-masters.xml");
        var expectedVouchers = LoadGolden("qa-sample-vouchers.xml");

        Assert.True(
            XNode.DeepEquals(expectedMasters, actual.Masters),
            $"Masters XML differed from golden fixture.{Environment.NewLine}Actual:{Environment.NewLine}{actual.Masters}");
        Assert.True(
            XNode.DeepEquals(expectedVouchers, actual.Vouchers),
            $"Vouchers XML differed from golden fixture.{Environment.NewLine}Actual:{Environment.NewLine}{actual.Vouchers}");
    }

    internal static SalesExportDatasetDto BuildQaSampleDataset()
    {
        var cgstSgst9 = new InvoiceTaxComponent[]
        {
            new(TaxComponentKind.Cgst, 9m, 100m, 9m),
            new(TaxComponentKind.Sgst, 9m, 100m, 9m),
        };
        var igst18 = new InvoiceTaxComponent[]
        {
            new(TaxComponentKind.Igst, 18m, 100m, 18m),
        };

        var sales = new List<SalesExportSummaryRowDto>
        {
            // TV-1: Walk-in cash sale (intrastate)
            Summary(SaleTv1Id, "A/2627/000001", null, "Cash", paid: 118m, due: 0m, taxable: 100m, tax: 18m, taxComponents: cgstSgst9),
            // TV-2: Credit sale to debtor (intrastate)
            Summary(SaleTv2Id, "A/2627/000002", "Ravi Stores", "Cash", paid: 0m, due: 118m, taxable: 100m, tax: 18m, taxComponents: cgstSgst9),
            // TV-3: Interstate UPI sale
            Summary(SaleTv3Id, "A/2627/000003", "Mehta Traders", "UPI", paid: 118m, due: 0m, taxable: 100m, tax: 18m, taxComponents: igst18),
            // TV-4: Mixed payment + store credit + due with Devanagari & ampersand customer name
            Summary(
                SaleTv4Id,
                "A/2627/000004",
                "शर्मा & संस",
                "Cash",
                paid: 50m,
                due: 38m,
                taxable: 100m,
                tax: 18m,
                creditNoteApplied: 30m,
                taxComponents: cgstSgst9),
            // TV-5: Exempt / 0% GST sale
            Summary(SaleTv5Id, "A/2627/000005", "Ravi Stores", "Cash", paid: 200m, due: 0m, taxable: 200m, tax: 0m, taxComponents: []),
        };

        var tv6Return = new ReturnAdjustmentEntry(
            ReturnAdjustmentEntryKind.Return,
            DayTwoUtc,
            DayTwo,
            ReturnTv6Id,
            "RET-2026-0001",
            DayTwoUtc,
            DayTwo,
            SaleTv2Id,
            "A/2627/000002",
            DayOneUtc,
            DayOne,
            "Ravi Stores",
            "proportional-line-tax/1",
            OriginalReturnedGross: 118m,
            FinancialAdjustment: 118m,
            TaxableAdjustment: 100m,
            TaxAdjustment: 18m,
            NonTaxAdjustment: 0m,
            TaxComponents: [new ReturnAdjustmentTaxComponent(18m, 100m, 18m)],
            Settlements: [new ReturnAdjustmentSettlement(ReturnSettlementKind.ReceivableReduction, 118m, null, null, null)],
            Lines: [],
            VoidReason: null,
            DocumentTaxComponents: cgstSgst9);

        var tv7Return = new ReturnAdjustmentEntry(
            ReturnAdjustmentEntryKind.Return,
            DayTwoUtc,
            DayTwo,
            ReturnTv7Id,
            "RET-2026-0002",
            DayTwoUtc,
            DayTwo,
            SaleTv1Id,
            "A/2627/000001",
            DayOneUtc,
            DayOne,
            null,
            "proportional-line-tax/1",
            OriginalReturnedGross: 118m,
            FinancialAdjustment: 118m,
            TaxableAdjustment: 100m,
            TaxAdjustment: 18m,
            NonTaxAdjustment: 0m,
            TaxComponents: [new ReturnAdjustmentTaxComponent(18m, 100m, 18m)],
            Settlements:
            [
                new ReturnAdjustmentSettlement(ReturnSettlementKind.StoreCreditIssued, 68m, null, StoreCreditId, "CN-0001"),
                new ReturnAdjustmentSettlement(ReturnSettlementKind.ExternalRefund, 50m, null, null, null),
            ],
            Lines: [],
            VoidReason: null,
            DocumentTaxComponents: cgstSgst9);

        var tv8Void = tv6Return with
        {
            Kind = ReturnAdjustmentEntryKind.VoidReversal,
            OriginalReturnedGross = -tv6Return.OriginalReturnedGross,
            FinancialAdjustment = -tv6Return.FinancialAdjustment,
            TaxableAdjustment = -tv6Return.TaxableAdjustment,
            TaxAdjustment = -tv6Return.TaxAdjustment,
            TaxComponents = [new ReturnAdjustmentTaxComponent(18m, -100m, -18m)],
            Settlements = [new ReturnAdjustmentSettlement(ReturnSettlementKind.ReceivableReduction, -118m, null, null, null)],
            DocumentTaxComponents =
            [
                new InvoiceTaxComponent(TaxComponentKind.Cgst, 9m, -100m, -9m),
                new InvoiceTaxComponent(TaxComponentKind.Sgst, 9m, -100m, -9m),
            ],
            VoidReason = "Entered in error",
        };

        var tv9Cancellation = new SaleCancellationAdjustmentEntry(
            CancellationTv9Id,
            CancelledSaleId,
            "SC-20261102-0001",
            "R/2627/000001",
            DayOne,
            DayTwo,
            DayTwoUtc,
            "Asia/Kolkata",
            "Customer cancelled",
            "receipt-cash-due/1",
            new InvoiceSeller("Intelibill QA", "Intelibill QA", "42 MG Road, Bengaluru", "29", "Karnataka", null, TaxRegime.Unregistered),
            new InvoiceBuyer("Ravi Stores", null, null, null, null, null),
            TotalAmount: 100m,
            RevenueAmount: 100m,
            RawCostAmount: 60m,
            RecordedCogs: 60m,
            DueReductionAmount: 60m,
            CashRefundAmount: 40m,
            Lines: []);

        var metadata = new SalesExportMetadataDto(
            "Intelibill QA",
            "42 MG Road, Bengaluru",
            "29ABCDE1234F1Z5",
            "Owner",
            GeneratedAt,
            DayOne,
            DayTwo,
            SalesExportLevel.LineItems);

        return new SalesExportDatasetDto(metadata, sales, [], [], [tv6Return, tv7Return, tv8Void])
        {
            CancellationAdjustments = [tv9Cancellation]
        };
    }

    private static SalesExportSummaryRowDto Summary(
        Guid saleId,
        string invoiceNumber,
        string? customerName,
        string paymentMethod,
        decimal paid,
        decimal due,
        decimal taxable,
        decimal tax,
        decimal creditNoteApplied = 0m,
        IReadOnlyList<InvoiceTaxComponent>? taxComponents = null) =>
        new(
            invoiceNumber,
            DayOneUtc,
            DayOne,
            customerName,
            paymentMethod,
            paid,
            due,
            taxable + tax,
            0m,
            taxable,
            tax,
            taxable + tax,
            null,
            0m,
            0m,
            0m,
            taxable + tax,
            false,
            1,
            creditNoteApplied,
            null,
            0m,
            taxComponents)
        {
            SaleId = saleId
        };

    private static XDocument LoadGolden(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "gst", "tally", fileName);
        return XDocument.Load(path, LoadOptions.None);
    }
}
