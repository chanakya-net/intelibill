using System.Globalization;
using System.Xml.Linq;
using ErrorOr;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Services.Exports;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

public sealed class SalesTallyXmlExportRendererTests
{
    private static readonly DateTimeOffset SoldAt = new(2026, 5, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ReturnedAt = new(2026, 5, 4, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset GeneratedAt = new(2026, 5, 31, 18, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly SoldOn = new(2026, 5, 1);
    private static readonly DateOnly ReturnedOn = new(2026, 5, 4);

    private readonly SalesTallyXmlExportRenderer _renderer = new(new AccountingVoucherValidator());

    // ── Envelope and ledgers ───────────────────────────────────────────────────

    [Fact]
    public async Task RenderAsync_WithValidDataset_ReturnsVersionedEnvelope()
    {
        var result = await RenderAsync(Dataset([Sale("INV-001", "Alice", "Cash", paid: 590m, due: 0m, (18m, 500m, 90m))]));

        Assert.Equal("application/zip", result.ContentType);
        var package = TallyImportXml.ReadPackage(result.Content);
        Assert.Equal([TallyImportXml.MastersEntryName, TallyImportXml.VouchersEntryName], package.EntryNames);

        Assert.Equal("ENVELOPE", package.Masters.Root!.Name.LocalName);
        Assert.Equal("Import Data", package.Masters.Descendants("TALLYREQUEST").Single().Value);
        Assert.Equal("All Masters", package.Masters.Descendants("REPORTNAME").Single().Value);
        Assert.Contains(
            package.Masters.Nodes().OfType<XComment>(),
            c => c.Value.Contains("tallyprime/1", StringComparison.Ordinal) && c.Value.Contains("accounting v2", StringComparison.Ordinal));

        Assert.Equal("ENVELOPE", package.Vouchers.Root!.Name.LocalName);
        Assert.Equal("Import Data", package.Vouchers.Descendants("TALLYREQUEST").Single().Value);
        Assert.Equal("Vouchers", package.Vouchers.Descendants("REPORTNAME").Single().Value);
        Assert.Contains(
            package.Vouchers.Nodes().OfType<XComment>(),
            c => c.Value.Contains("tallyprime/1", StringComparison.Ordinal) && c.Value.Contains("accounting v2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RenderAsync_WithEmptyDataset_ReturnsValidEnvelopeWithNoVouchers()
    {
        var package = TallyImportXml.ReadPackage((await RenderAsync(Dataset([]))).Content);

        Assert.Empty(package.Vouchers.Descendants("VOUCHER"));
        Assert.NotEmpty(package.Masters.Descendants("LEDGER"));
    }

    [Fact]
    public async Task RenderAsync_CreatesLedgerMasterForEveryLedgerUsed()
    {
        var sale = Sale("INV-001", "Customer A", "Cash", paid: 1062m, due: 0m, (18m, 900m, 162m));
        var package = TallyImportXml.ReadPackage((await RenderAsync(Dataset(
            [sale],
            [
                Return("RET-1", sale, financial: 130m, taxable: 100m, tax: 18m, nonTax: 12m,
                    Settle(ReturnSettlementKind.ExternalRefund, 130m)),
            ]))).Content);

        var masters = TallyImportXml.ReadLedgerMasters(package.Masters);
        var usedLedgers = package.Vouchers.Descendants("LEDGERNAME").Select(l => l.Value).Distinct();

        Assert.All(usedLedgers, ledger => Assert.True(masters.ContainsKey(ledger), $"No master for {ledger}"));
        Assert.Equal(("Sales Accounts", false), masters["Sales"]);
        Assert.Equal(("Cash-in-Hand", false), masters["Cash"]);
        Assert.Equal(("Bank Accounts", false), masters["UPI"]);
        Assert.Equal(("Bank Accounts", false), masters["Card"]);
        Assert.Equal(("Sundry Debtors", true), masters["Customer A"]);
        Assert.Equal(("Duties & Taxes", false), masters["Output GST 18%"]);
        Assert.Equal(("Current Liabilities", false), masters["Credit Note Liability"]);
        Assert.Equal(("Current Liabilities", false), masters["Customer Refunds Clearing"]);
        Assert.Equal(("Indirect Expenses", false), masters["Sales Return Adjustments"]);
    }

    // ── Sales vouchers ─────────────────────────────────────────────────────────

    [Fact]
    public async Task RenderAsync_WithNormalSale_UsesTaxableSalesCreditAndDebitPayment()
    {
        var voucher = SingleVoucher(Parse(await RenderAsync(Dataset([Sale("INV-001", "Alice", "Cash", paid: 590m, due: 0m, (18m, 500m, 90m))]))), "Sales");

        Assert.Equal("INV-001", voucher.Element("VOUCHERNUMBER")!.Value);
        Assert.Equal("20260501", voucher.Element("DATE")!.Value);
        Assert.Equal("Cash", voucher.Element("PARTYLEDGERNAME")!.Value);
        Assert.Equal(
            [("Cash", 590m, true), ("Sales", 500m, false), ("Output GST 18%", 90m, false)],
            Lines(voucher));
    }

    [Fact]
    public async Task RenderAsync_GroupsGstByTaxRatePerInvoice()
    {
        var doc = Parse(await RenderAsync(Dataset(
        [
            Sale("INV-001", "Alice", "Cash", paid: 223m, due: 0m, (18m, 100m, 18m), (5m, 100m, 5m)),
            Sale("INV-002", "Bob", "UPI", paid: 236m, due: 0m, (18m, 150m, 27m), (18m, 50m, 9m)),
        ])));

        var vouchers = doc.Descendants("VOUCHER").ToDictionary(v => v.Element("VOUCHERNUMBER")!.Value);
        Assert.Equal(
            [("Output GST 5%", 5m, false), ("Output GST 18%", 18m, false)],
            Lines(vouchers["INV-001"]).Where(l => l.Ledger.StartsWith("Output GST", StringComparison.Ordinal)));
        Assert.Equal(
            [("Output GST 18%", 36m, false)],
            Lines(vouchers["INV-002"]).Where(l => l.Ledger.StartsWith("Output GST", StringComparison.Ordinal)));
        AssertEveryVoucherBalances(doc);
    }

    [Fact]
    public async Task RenderAsync_IssuedDocument_PostsItsComponentLedgers()
    {
        var intrastate = Sale("A/2627/000001", "Alice", "Cash", paid: 118m, due: 0m, (18m, 100m, 18m));
        var interstate = Sale("A/2627/000002", "Bob", "Cash", paid: 118m, due: 0m, (18m, 100m, 18m));
        var package = TallyImportXml.ReadPackage((await RenderAsync(Dataset(
        [
            (intrastate.Summary with { TaxComponents = [new(TaxComponentKind.Cgst, 9m, 100m, 9m), new(TaxComponentKind.Sgst, 9m, 100m, 9m)] }, intrastate.Lines),
            (interstate.Summary with { TaxComponents = [new(TaxComponentKind.Igst, 18m, 100m, 18m)] }, interstate.Lines),
        ]))).Content);

        var vouchers = package.Vouchers.Descendants("VOUCHER").ToDictionary(v => v.Element("VOUCHERNUMBER")!.Value);
        Assert.Equal(
            [("Cash", 118m, true), ("Sales", 100m, false), ("Output CGST 9%", 9m, false), ("Output SGST 9%", 9m, false)],
            Lines(vouchers["A/2627/000001"]));
        Assert.Equal(
            [("Cash", 118m, true), ("Sales", 100m, false), ("Output IGST 18%", 18m, false)],
            Lines(vouchers["A/2627/000002"]));
        var masters = TallyImportXml.ReadLedgerMasters(package.Masters);
        Assert.Equal("Duties & Taxes", masters["Output CGST 9%"].Parent);
        Assert.Equal("Duties & Taxes", masters["Output IGST 18%"].Parent);
        AssertEveryVoucherBalances(package.Vouchers);
    }

    [Fact]
    public async Task RenderAsync_SaleJustAfterMidnightIst_IsDatedOnItsBusinessDay()
    {
        var sale = Sale("A/2728/000001", "Alice", "Cash", paid: 118m, due: 0m, (18m, 100m, 18m));
        var early = sale.Summary with { SaleDate = new DateTimeOffset(2027, 3, 31, 19, 0, 0, TimeSpan.Zero), BusinessDate = new DateOnly(2027, 4, 1) };

        var voucher = SingleVoucher(Parse(await RenderAsync(Dataset([(early, sale.Lines)]))), "Sales");

        Assert.Equal("20270401", voucher.Element("DATE")!.Value);
    }

    [Theory]
    [InlineData("Alice", "Alice")]
    [InlineData(null, "Walk-in Customer")]
    public async Task RenderAsync_WithDueAmount_DebitsCustomerLedger(string? customerName, string expectedLedger)
    {
        var voucher = SingleVoucher(Parse(await RenderAsync(Dataset([Sale("INV-001", customerName, "Cash", paid: 90m, due: 500m, (18m, 500m, 90m))]))), "Sales");

        Assert.Contains((expectedLedger, 500m, true), Lines(voucher));
        Assert.Contains(("Cash", 90m, true), Lines(voucher));
    }

    [Theory]
    [InlineData("Cash", "Cash")]
    [InlineData("UPI", "UPI")]
    [InlineData("Card", "Card")]
    [InlineData("Credit", "Customer Receivable")]
    public async Task RenderAsync_WithPaymentMethods_CreatesCorrectPaymentLedgers(string method, string expectedLedger)
    {
        var voucher = SingleVoucher(Parse(await RenderAsync(Dataset([Sale("INV-001", "Alice", method, paid: 118m, due: 0m, (18m, 100m, 18m))]))), "Sales");

        Assert.Contains((expectedLedger, 118m, true), Lines(voucher));
    }

    [Fact]
    public async Task RenderAsync_WithCreditNoteApplied_DebitsLiabilityNotTender()
    {
        var (summary, lines) = Sale("INV-001", "Alice", "Cash", paid: 250m, due: 0m, (18m, 254.24m, 45.76m));
        var sale = (summary with { CreditNoteAppliedAmount = 50m }, lines);

        var voucher = SingleVoucher(Parse(await RenderAsync(Dataset([sale]))), "Sales");

        Assert.Contains(("Credit Note Liability", 50m, true), Lines(voucher));
        Assert.Contains(("Cash", 250m, true), Lines(voucher));
        Assert.DoesNotContain(Lines(voucher), l => l.Ledger is "UPI" or "Card");
    }

    [Fact]
    public async Task RenderAsync_SaleThatDoesNotBalance_IsRefusedNotPlugged()
    {
        // Paid ₹1100 against ₹590 of value: the old exporter wrote this as-is.
        var result = await _renderer.RenderAsync(
            Dataset([Sale("INV-009", "Alice", "Cash", paid: 1000m, due: 100m, (18m, 500m, 90m))]),
            TallyExportOptions.Default,
            CancellationToken.None);

        Assert.True(result.IsError);
        var error = Assert.Single(result.Errors);
        Assert.Equal(ErrorType.Conflict, error.Type);
        Assert.Equal("Export.VoucherUnbalanced", error.Code);
        Assert.Contains("INV-009", error.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderAsync_SummaryOnlyMultipleRatesAcrossInvoices_RefusedRatherThanGuessed()
    {
        var first = Sale("INV-001", "Alice", "Cash", paid: 118m, due: 0m, (18m, 100m, 18m));
        var second = Sale("INV-002", "Bob", "UPI", paid: 105m, due: 0m, (5m, 100m, 5m));
        var dataset = Dataset([first, second]) with { LineItemRows = [] };

        var result = await _renderer.RenderAsync(dataset, TallyExportOptions.Default, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.All(result.Errors, e => Assert.Equal("Export.VoucherUnbalanced", e.Code));
    }

    [Fact]
    public async Task RenderAsync_WithZeroValueSale_WritesNoVoucher()
    {
        var doc = Parse(await RenderAsync(Dataset([Sale("INV-000", "Alice", "Cash", paid: 0m, due: 0m, (0m, 0m, 0m))])));

        Assert.Empty(doc.Descendants("VOUCHER"));
    }

    // ── Return vouchers ────────────────────────────────────────────────────────

    [Fact]
    public async Task RenderAsync_PartialRefund_PostsApprovedAdjustmentNotOriginalValue()
    {
        var sale = Sale("INV-001", null, "Cash", paid: 118m, due: 0m, (18m, 100m, 18m));
        var doc = Parse(await RenderAsync(Dataset(
            [sale],
            [Return("RET-1", sale, financial: 50m, taxable: 42.37m, tax: 7.63m, nonTax: 0m, Settle(ReturnSettlementKind.ExternalRefund, 50m))])));

        var voucher = SingleVoucher(doc, "Credit Note");
        Assert.Equal("RET-1", voucher.Element("VOUCHERNUMBER")!.Value);
        Assert.Equal("20260504", voucher.Element("DATE")!.Value);
        Assert.Equal("INV-001", voucher.Element("REFERENCE")!.Value);
        Assert.Equal("20260501", voucher.Element("REFERENCEDATE")!.Value);
        Assert.Contains("proportional-line-tax/1", voucher.Element("NARRATION")!.Value, StringComparison.Ordinal);
        Assert.Equal(
            [("Customer Refunds Clearing", 50m, false), ("Sales", 42.37m, true), ("Output GST 18%", 7.63m, true)],
            Lines(voucher));
        AssertEveryVoucherBalances(doc);
    }

    [Fact]
    public async Task RenderAsync_ReturnOfIssuedDocument_ReversesItsComponentLedgers()
    {
        var sale = Sale("A/2627/000001", "Alice", "Cash", paid: 118m, due: 0m, (18m, 100m, 18m));
        var documented = sale.Summary with { TaxComponents = [new(TaxComponentKind.Cgst, 9m, 100m, 9m), new(TaxComponentKind.Sgst, 9m, 100m, 9m)] };
        var entry = Return("RET-1", sale, financial: 59m, taxable: 50m, tax: 9m, nonTax: 0m, Settle(ReturnSettlementKind.ExternalRefund, 59m))
            with { DocumentTaxComponents = [new(TaxComponentKind.Cgst, 9m, 50m, 4.5m), new(TaxComponentKind.Sgst, 9m, 50m, 4.5m)] };

        var doc = Parse(await RenderAsync(Dataset([(documented, sale.Lines)], [entry])));

        Assert.Equal(
            [("Customer Refunds Clearing", 59m, false), ("Sales", 50m, true), ("Output CGST 9%", 4.5m, true), ("Output SGST 9%", 4.5m, true)],
            Lines(SingleVoucher(doc, "Credit Note")));
        Assert.DoesNotContain(doc.Descendants("LEDGERNAME"), l => l.Value.StartsWith("Output GST", StringComparison.Ordinal));
        AssertEveryVoucherBalances(doc);
    }

    [Fact]
    public async Task RenderAsync_ReturnReferencesTheInvoicesBusinessDate()
    {
        var sale = Sale("A/2728/000001", "Alice", "Cash", paid: 118m, due: 0m, (18m, 100m, 18m));
        var early = sale.Summary with { SaleDate = new DateTimeOffset(2027, 3, 31, 19, 0, 0, TimeSpan.Zero), BusinessDate = new DateOnly(2027, 4, 1) };
        var entry = Return("RET-1", (early, sale.Lines), financial: 118m, taxable: 100m, tax: 18m, nonTax: 0m, Settle(ReturnSettlementKind.ExternalRefund, 118m))
            with { PostedAt = new DateTimeOffset(2027, 4, 2, 20, 0, 0, TimeSpan.Zero), BusinessDate = new DateOnly(2027, 4, 3) };

        var voucher = SingleVoucher(Parse(await RenderAsync(Dataset([(early, sale.Lines)], [entry]))), "Credit Note");

        Assert.Equal("20270403", voucher.Element("DATE")!.Value);
        Assert.Equal("20270401", voucher.Element("REFERENCEDATE")!.Value);
    }

    [Fact]
    public async Task RenderAsync_FractionalComponentRate_KeepsItsDigits()
    {
        var sale = Sale("A/2627/000001", "Alice", "Cash", paid: 100.25m, due: 0m, (0.25m, 100m, 0.25m));
        var documented = sale.Summary with { TaxComponents = [new(TaxComponentKind.Cgst, 0.125m, 100m, 0.13m), new(TaxComponentKind.Sgst, 0.125m, 100m, 0.12m)] };

        var voucher = SingleVoucher(Parse(await RenderAsync(Dataset([(documented, sale.Lines)]))), "Sales");

        Assert.Contains(("Output CGST 0.125%", 0.13m, false), Lines(voucher));
        Assert.Contains(("Output SGST 0.125%", 0.12m, false), Lines(voucher));
    }

    [Fact]
    public async Task RenderAsync_MixedSettlement_CreditsEachLegSeparately()
    {
        var sale = Sale("INV-001", "Asha", "Cash", paid: 78m, due: 40m, (18m, 100m, 18m));
        var doc = Parse(await RenderAsync(Dataset(
            [sale],
            [
                Return("RET-1", sale, financial: 100m, taxable: 84.75m, tax: 15.25m, nonTax: 0m,
                    Settle(ReturnSettlementKind.ReceivableReduction, 40m),
                    Settle(ReturnSettlementKind.StoreCreditIssued, 60m, "CN-0001")),
            ])));

        var voucher = SingleVoucher(doc, "Credit Note");
        var credits = Lines(voucher).Where(l => !l.IsDebit).ToList();
        Assert.Equal([("Asha", 40m, false), ("Credit Note Liability", 60m, false)], credits);
        Assert.Contains("CN-0001", voucher.Element("NARRATION")!.Value, StringComparison.Ordinal);
        AssertEveryVoucherBalances(doc);
    }

    [Fact]
    public async Task RenderAsync_ZeroRefund_EmitsNoReturnVoucher()
    {
        var sale = Sale("INV-001", "Alice", "Cash", paid: 118m, due: 0m, (18m, 100m, 18m));

        var doc = Parse(await RenderAsync(Dataset([sale], [Return("RET-0", sale, financial: 0m, taxable: 0m, tax: 0m, nonTax: 0m)])));

        Assert.DoesNotContain(doc.Descendants("VOUCHER"), v => (string)v.Attribute("VCHTYPE")! != "Sales");
    }

    [Fact]
    public async Task RenderAsync_OverRefund_DebitsCommercialAdjustmentWithoutTax()
    {
        var sale = Sale("INV-001", "Alice", "Cash", paid: 118m, due: 0m, (18m, 100m, 18m));
        var doc = Parse(await RenderAsync(Dataset(
            [sale],
            [Return("RET-1", sale, financial: 130m, taxable: 100m, tax: 18m, nonTax: 12m, Settle(ReturnSettlementKind.ExternalRefund, 130m))])));

        Assert.Contains(("Sales Return Adjustments", 12m, true), Lines(SingleVoucher(doc, "Credit Note")));
        AssertEveryVoucherBalances(doc);
    }

    [Fact]
    public async Task RenderAsync_ReturnAcrossRates_PostsGstPerRate()
    {
        var sale = Sale("INV-001", "Alice", "Cash", paid: 223m, due: 0m, (18m, 100m, 18m), (5m, 100m, 5m));
        var entry = Return("RET-1", sale, financial: 223m, taxable: 200m, tax: 23m, nonTax: 0m, Settle(ReturnSettlementKind.ExternalRefund, 223m))
            with { TaxComponents = [new(5m, 100m, 5m), new(18m, 100m, 18m)] };

        var doc = Parse(await RenderAsync(Dataset([sale], [entry])));

        Assert.Equal(
            [("Customer Refunds Clearing", 223m, false), ("Sales", 200m, true), ("Output GST 5%", 5m, true), ("Output GST 18%", 18m, true)],
            Lines(SingleVoucher(doc, "Credit Note")));
    }

    [Fact]
    public async Task RenderAsync_VoidReversal_SwapsSidesAndReferencesOriginal()
    {
        var sale = Sale("INV-001", "Asha", "Cash", paid: 78m, due: 40m, (18m, 100m, 18m));
        var original = Return("RET-1", sale, financial: 100m, taxable: 84.75m, tax: 15.25m, nonTax: 0m,
            Settle(ReturnSettlementKind.ReceivableReduction, 40m),
            Settle(ReturnSettlementKind.StoreCreditIssued, 60m, "CN-0001"));
        var reversal = Negate(original) with
        {
            Kind = ReturnAdjustmentEntryKind.VoidReversal,
            PostedAt = new DateTimeOffset(2026, 6, 2, 9, 0, 0, TimeSpan.Zero),
            BusinessDate = new DateOnly(2026, 6, 2),
            VoidReason = "Entered twice",
        };

        var doc = Parse(await RenderAsync(Dataset([], [reversal])));

        var voucher = SingleVoucher(doc, "Journal");
        Assert.Equal($"{original.SaleReturnId:D}-void", (string)voucher.Attribute("REMOTEID")!);
        Assert.Equal("RET-1-VOID", voucher.Element("VOUCHERNUMBER")!.Value);
        Assert.Equal("20260602", voucher.Element("DATE")!.Value);
        Assert.Equal("RET-1", voucher.Element("REFERENCE")!.Value);
        Assert.Equal("20260504", voucher.Element("REFERENCEDATE")!.Value);
        Assert.Equal("Asha", voucher.Element("PARTYLEDGERNAME")!.Value);
        Assert.Contains("Entered twice", voucher.Element("NARRATION")!.Value, StringComparison.Ordinal);
        Assert.Equal(
            [("Asha", 40m, true), ("Sales", 84.75m, false), ("Output GST 18%", 15.25m, false), ("Credit Note Liability", 60m, true)],
            Lines(voucher));
        AssertEveryVoucherBalances(doc);
    }

    [Fact]
    public async Task RenderAsync_SalesAndReturns_EveryVoucherBalances()
    {
        var first = Sale("INV-001", "Asha", "Cash", paid: 78m, due: 40m, (18m, 100m, 18m));
        var second = Sale("INV-002", null, "UPI", paid: 223m, due: 0m, (18m, 100m, 18m), (5m, 100m, 5m));
        var doc = Parse(await RenderAsync(Dataset(
            [first, second],
            [
                Return("RET-1", first, financial: 100m, taxable: 84.75m, tax: 15.25m, nonTax: 0m,
                    Settle(ReturnSettlementKind.ReceivableReduction, 40m),
                    Settle(ReturnSettlementKind.StoreCreditIssued, 60m, "CN-0001")),
                Return("RET-2", second, financial: 50m, taxable: 42.37m, tax: 7.63m, nonTax: 0m,
                    Settle(ReturnSettlementKind.ExternalRefund, 50m)),
                Return("RET-3", second, financial: 0m, taxable: 0m, tax: 0m, nonTax: 0m),
            ])));

        Assert.Equal(2, doc.Descendants("VOUCHER").Count(v => (string)v.Attribute("VCHTYPE")! == "Sales"));
        Assert.Equal(2, doc.Descendants("VOUCHER").Count(v => (string)v.Attribute("VCHTYPE")! == "Credit Note"));
        AssertEveryVoucherBalances(doc);
    }

    // ── TallyPrime schema details & package ────────────────────────────────────

    [Fact]
    public async Task RenderAsync_DebtorSaleAndReturn_EmitPartyFirstSignAndBillAllocations()
    {
        var creditSale = Sale("A/2627/000001", "Ravi Stores", "Cash", paid: 0m, due: 118m, (18m, 100m, 18m));
        var cashSale = Sale("A/2627/000002", null, "Cash", paid: 118m, due: 0m, (18m, 100m, 18m));
        var creditNote = Return(
            "RET-1",
            creditSale,
            financial: 118m,
            taxable: 100m,
            tax: 18m,
            nonTax: 0m,
            Settle(ReturnSettlementKind.ReceivableReduction, 118m));

        var doc = Parse(await RenderAsync(Dataset([creditSale, cashSale], [creditNote])));

        var vouchers = doc.Descendants("VOUCHER").ToDictionary(v => v.Element("VOUCHERNUMBER")!.Value);

        var debtorVoucher = vouchers["A/2627/000001"];
        Assert.Equal(creditSale.Summary.SaleId.ToString("D"), (string)debtorVoucher.Attribute("REMOTEID")!);
        Assert.Equal("Ravi Stores", debtorVoucher.Element("PARTYLEDGERNAME")!.Value);
        var debtorFirstEntry = debtorVoucher.Elements("ALLLEDGERENTRIES.LIST").First();
        Assert.Equal("Ravi Stores", debtorFirstEntry.Element("LEDGERNAME")!.Value);
        Assert.Equal("Yes", debtorFirstEntry.Element("ISDEEMEDPOSITIVE")!.Value);
        Assert.Equal("Yes", debtorFirstEntry.Element("ISPARTYLEDGER")!.Value);
        Assert.Equal("-118.00", debtorFirstEntry.Element("AMOUNT")!.Value);
        var newRef = Assert.Single(debtorFirstEntry.Elements("BILLALLOCATIONS.LIST"));
        Assert.Equal("A/2627/000001", newRef.Element("NAME")!.Value);
        Assert.Equal("New Ref", newRef.Element("BILLTYPE")!.Value);
        Assert.Equal("-118.00", newRef.Element("AMOUNT")!.Value);

        var cashVoucher = vouchers["A/2627/000002"];
        Assert.Equal("Cash", cashVoucher.Element("PARTYLEDGERNAME")!.Value);
        var cashFirstEntry = cashVoucher.Elements("ALLLEDGERENTRIES.LIST").First();
        Assert.Equal("Cash", cashFirstEntry.Element("LEDGERNAME")!.Value);
        Assert.Equal("Yes", cashFirstEntry.Element("ISPARTYLEDGER")!.Value);
        Assert.Empty(cashFirstEntry.Elements("BILLALLOCATIONS.LIST"));

        var cnVoucher = vouchers["RET-1"];
        Assert.Equal(creditNote.SaleReturnId.ToString("D"), (string)cnVoucher.Attribute("REMOTEID")!);
        var cnFirstEntry = cnVoucher.Elements("ALLLEDGERENTRIES.LIST").First();
        Assert.Equal("Ravi Stores", cnFirstEntry.Element("LEDGERNAME")!.Value);
        Assert.Equal("No", cnFirstEntry.Element("ISDEEMEDPOSITIVE")!.Value);
        Assert.Equal("Yes", cnFirstEntry.Element("ISPARTYLEDGER")!.Value);
        Assert.Equal("118.00", cnFirstEntry.Element("AMOUNT")!.Value);
        var agstRef = Assert.Single(cnFirstEntry.Elements("BILLALLOCATIONS.LIST"));
        Assert.Equal("A/2627/000001", agstRef.Element("NAME")!.Value);
        Assert.Equal("Agst Ref", agstRef.Element("BILLTYPE")!.Value);
        Assert.Equal("118.00", agstRef.Element("AMOUNT")!.Value);
    }

    [Fact]
    public async Task RenderAsync_CompanyNameOption_EmitsSvCurrentCompanyOnlyWhenConfigured()
    {
        var dataset = Dataset([Sale("INV-001", "Alice", "Cash", paid: 118m, due: 0m, (18m, 100m, 18m))]);

        var withoutCompany = TallyImportXml.ReadPackage((await RenderAsync(dataset, TallyExportOptions.Default)).Content);
        Assert.Empty(withoutCompany.Masters.Descendants("STATICVARIABLES"));
        Assert.Empty(withoutCompany.Vouchers.Descendants("STATICVARIABLES"));

        var withCompany = TallyImportXml.ReadPackage((await RenderAsync(dataset, new TallyExportOptions("Green Mart Retail"))).Content);
        Assert.Equal("Green Mart Retail", withCompany.Masters.Descendants("SVCURRENTCOMPANY").Single().Value);
        Assert.Equal("Green Mart Retail", withCompany.Vouchers.Descendants("SVCURRENTCOMPANY").Single().Value);
    }

    [Fact]
    public async Task RenderAsync_SpecialCharactersAndDevanagari_EscapeAndRoundTrip()
    {
        const string customer = "शर्मा & संस <Retail>";
        var dataset = Dataset([Sale("INV-001", customer, "Cash", paid: 0m, due: 118m, (18m, 100m, 18m))]);

        var package = TallyImportXml.ReadPackage((await RenderAsync(dataset, new TallyExportOptions("ग्रीन मार्ट & Co"))).Content);

        Assert.Equal("ग्रीन मार्ट & Co", package.Vouchers.Descendants("SVCURRENTCOMPANY").Single().Value);
        Assert.Equal(customer, package.Vouchers.Descendants("PARTYLEDGERNAME").Single().Value);
        var masters = TallyImportXml.ReadLedgerMasters(package.Masters);
        Assert.True(masters.ContainsKey(customer));
    }

    [Fact]
    public async Task RenderAsync_SameInput_ProducesDeterministicZipBytes()
    {
        var sale = Sale("INV-001", "Ravi Stores", "Cash", paid: 0m, due: 118m, (18m, 100m, 18m));
        var dataset = Dataset([sale]);
        var options = new TallyExportOptions("Green Mart Retail");

        var first = await RenderAsync(dataset, options);
        var second = await RenderAsync(dataset, options);

        Assert.Equal(first.Content, second.Content);
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private Task<SalesExportResult> RenderAsync(SalesExportDatasetDto dataset) =>
        RenderAsync(dataset, TallyExportOptions.Default);

    private async Task<SalesExportResult> RenderAsync(SalesExportDatasetDto dataset, TallyExportOptions options)
    {
        var result = await _renderer.RenderAsync(dataset, options, CancellationToken.None);
        Assert.False(result.IsError, result.IsError ? result.FirstError.Description : null);
        return result.Value;
    }

    /// <summary>Parses every voucher and sums its signed lines: signed amounts must sum to zero to the paisa.</summary>
    private static void AssertEveryVoucherBalances(XDocument vouchersDocument)
    {
        foreach (var voucher in vouchersDocument.Descendants("VOUCHER"))
        {
            var entries = voucher.Elements("ALLLEDGERENTRIES.LIST").ToList();
            Assert.True(entries.Count >= 2);
            var signedSum = 0m;
            foreach (var entry in entries)
            {
                var amount = decimal.Parse(entry.Element("AMOUNT")!.Value, CultureInfo.InvariantCulture);
                var isDebit = entry.Element("ISDEEMEDPOSITIVE")!.Value == "Yes";
                Assert.True(isDebit ? amount < 0m : amount > 0m);
                signedSum += amount;
            }

            Assert.Equal(0m, signedSum);
        }
    }

    private static List<(string Ledger, decimal Amount, bool IsDebit)> Lines(XElement voucher) =>
        TallyImportXml.ReadVoucherLines(voucher);

    private static XElement SingleVoucher(XDocument document, string type) =>
        TallyImportXml.SingleVoucher(document, type);

    private static XDocument Parse(SalesExportResult result) =>
        TallyImportXml.ReadVouchers(result.Content);

    private static SalesExportDatasetDto Dataset(
        IReadOnlyList<(SalesExportSummaryRowDto Summary, List<SalesExportLineItemRowDto> Lines)> sales,
        IReadOnlyList<ReturnAdjustmentEntry>? returns = null)
    {
        var lines = sales.SelectMany(s => s.Lines).ToList();
        var taxBreakup = lines
            .GroupBy(l => l.TaxRatePercent)
            .Select(g => new SalesExportTaxBreakupDto(g.Key, g.Sum(l => l.TaxableAmount), g.Sum(l => l.TaxAmount), 0m, 0m))
            .ToList();
        var metadata = new SalesExportMetadataDto(
            "Green Mart",
            "12 Market Lane, Mumbai",
            "27ABCDE1234F1Z5",
            "Ravi Kumar",
            GeneratedAt,
            new DateOnly(2026, 5, 1),
            new DateOnly(2026, 5, 31),
            SalesExportLevel.LineItems);

        return new SalesExportDatasetDto(metadata, sales.Select(s => s.Summary).ToList(), lines, taxBreakup, returns ?? []);
    }

    private static (SalesExportSummaryRowDto Summary, List<SalesExportLineItemRowDto> Lines) Sale(
        string invoiceNumber,
        string? customerName,
        string paymentMethod,
        decimal paid,
        decimal due,
        params (decimal Rate, decimal Taxable, decimal Tax)[] lines)
    {
        var taxable = lines.Sum(l => l.Taxable);
        var tax = lines.Sum(l => l.Tax);
        var summary = new SalesExportSummaryRowDto(
            invoiceNumber, SoldAt, SoldOn, customerName, paymentMethod, paid, due, taxable + tax, 0m, taxable, tax, taxable + tax,
            null, 0m, 0m, 0m, taxable + tax, false, lines.Length)
        {
            SaleId = Guid.NewGuid()
        };
        var lineRows = lines
            .Select(l => new SalesExportLineItemRowDto(
                invoiceNumber, SoldAt, SoldOn, customerName, "Product", 1m, l.Taxable, 0m, 0m, l.Rate, l.Taxable, l.Tax, l.Taxable + l.Tax, false, 0m, null, null))
            .ToList();
        return (summary, lineRows);
    }

    private static ReturnAdjustmentEntry Return(
        string returnNumber,
        (SalesExportSummaryRowDto Summary, List<SalesExportLineItemRowDto> Lines) sale,
        decimal financial,
        decimal taxable,
        decimal tax,
        decimal nonTax,
        params ReturnAdjustmentSettlement[] settlements) =>
        new(
            ReturnAdjustmentEntryKind.Return,
            ReturnedAt,
            ReturnedOn,
            Guid.NewGuid(),
            returnNumber,
            ReturnedAt,
            ReturnedOn,
            sale.Summary.SaleId,
            sale.Summary.InvoiceNumber,
            sale.Summary.SaleDate,
            sale.Summary.BusinessDate,
            sale.Summary.CustomerName,
            "proportional-line-tax/1",
            OriginalReturnedGross: 118m,
            financial,
            taxable,
            tax,
            nonTax,
            taxable == 0m && tax == 0m ? [] : [new ReturnAdjustmentTaxComponent(18m, taxable, tax)],
            settlements,
            [],
            null);

    private static ReturnAdjustmentSettlement Settle(ReturnSettlementKind kind, decimal amount, string? creditNoteCode = null) =>
        new(kind, amount, null, creditNoteCode is null ? null : Guid.NewGuid(), creditNoteCode);

    private static ReturnAdjustmentEntry Negate(ReturnAdjustmentEntry entry) =>
        entry with
        {
            OriginalReturnedGross = -entry.OriginalReturnedGross,
            FinancialAdjustment = -entry.FinancialAdjustment,
            TaxableAdjustment = -entry.TaxableAdjustment,
            TaxAdjustment = -entry.TaxAdjustment,
            NonTaxAdjustment = -entry.NonTaxAdjustment,
            TaxComponents = entry.TaxComponents.Select(c => c with { TaxableAmount = -c.TaxableAmount, TaxAmount = -c.TaxAmount }).ToList(),
            Settlements = entry.Settlements.Select(s => s with { Amount = -s.Amount }).ToList(),
        };
}
