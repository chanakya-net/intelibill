using System.Xml.Linq;
using ErrorOr;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Services.Exports;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed class TallySalesVoucherExportTests
#pragma warning restore CA1506
{
    private static readonly Guid ShopId = Guid.Parse("60000000-0000-4000-8000-000000000001");
    private static readonly Guid BuyerId = Guid.Parse("A1230000-0000-4000-8000-000000000001");
    private static readonly DateTimeOffset SoldAt = new(2026, 4, 30, 19, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly SaleDay = new(2026, 5, 1);
    private static readonly DateOnly ReturnDay = new(2026, 5, 4);
    private static readonly DateTimeOffset ReturnedAt = new(2026, 5, 4, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Export_UsesBusinessDateSignedEntriesAndMastersForPostedLedgers()
    {
        var ledgers = CreateLedgers();
        var sale = BuildSale(PaymentMethod.Cash, 223m, 0m, [Goods(100m, 18m), Goods(100m, 5m)]);

        var file = await RenderFile(ledgers, Sales(sale, ledgers));
        var package = TallyImportXml.ReadPackage(file.Content);
        var voucher = TallyImportXml.SingleVoucher(package.Vouchers, "Sales");
        var entries = TallyImportXml.ReadVoucherLines(voucher);
        var masters = TallyImportXml.ReadLedgerMasters(package.Masters);

        Assert.Equal(sale.Id.ToString("D"), voucher.Attribute("REMOTEID")?.Value);
        Assert.Equal("20260501", voucher.Element("DATE")?.Value);
        Assert.Equal("Cash", voucher.Element("PARTYLEDGERNAME")?.Value);
        Assert.Equal(
            [("Cash", 223m, true), ("Sales", 200m, false), ("Output GST 5%", 5m, false), ("Output GST 18%", 18m, false)],
            entries);
        Assert.All(entries, entry => Assert.Contains(entry.Ledger, masters.Keys));
        Assert.Equal(("Cash-in-Hand", false), masters["Cash"]);
        Assert.Equal(("Duties & Taxes", false), masters["Output GST 18%"]);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task Export_DefaultWalkInKeepsTheSignedPostingsFromTheEarlierTallyQaSample()
#pragma warning restore CA1506
    {
        var ledgers = CreateLedgers();
        var sale = BuildSale(PaymentMethod.Cash, 118m, 0m, [Goods(100m, 18m)]);
        var taxes = new InvoiceTaxComponent[]
        {
            new(TaxComponentKind.Cgst, 9m, 100m, 9m),
            new(TaxComponentKind.Sgst, 9m, 100m, 9m),
        };
        sale.AttachInvoiceDocument(new IssuedInvoiceSnapshot(
            IssuedInvoiceSnapshot.CurrentVersion, InvoiceDocumentType.TaxInvoice, SoldAt, SaleDay, 2026, "A", sale.InvoiceNumber,
            new InvoiceSeller("Shop", "Shop", "Address", "29", "Karnataka", "29ABCDE1234F1ZW", TaxRegime.Regular),
            new InvoiceBuyer(null, null, null, null, null, null), "29", "Karnataka", false, false,
            [new(1, "Rice", "1006", "KGS", 1m, 100m, 0m, 100m, 18m, false, taxes, 118m, GstSupplyClass.Taxable, sale.Items[0].Id)],
            new(100m, 0m, taxes, 18m, 0m, 118m), [], InvoiceSignatureMode.AuthorisedSignatory, "Recorded"), GstReturnMonth.Of(SaleDay));

        var original = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "fixtures", "gst", "tally", "qa-sample-vouchers.xml"));
        var legacyWalkIn = Assert.Single(
            original.Descendants("VOUCHER"),
            voucher => voucher.Element("VOUCHERNUMBER")?.Value == "A/2627/000001");
        var file = await RenderFile(ledgers, Sales(sale, ledgers));
        var updated = TallyImportXml.SingleVoucher(TallyImportXml.ReadVouchers(file.Content), "Sales");

        Assert.Equal(TallyImportXml.ReadVoucherLines(legacyWalkIn), TallyImportXml.ReadVoucherLines(updated));
    }

    [Theory]
    [InlineData(PaymentMethod.UPI, "UPI")]
    [InlineData(PaymentMethod.Card, "Card")]
    public async Task Export_ClearsElectronicTendersInTheirOwnLedgers(PaymentMethod method, string expected)
    {
        var ledgers = CreateLedgers();
        var sale = BuildSale(method, 118m, 0m, [Goods(100m, 18m)]);
        var file = await RenderFile(ledgers, Sales(sale, ledgers));
        var voucher = TallyImportXml.SingleVoucher(TallyImportXml.ReadVouchers(file.Content), "Sales");

        Assert.Contains((expected, 118m, true), TallyImportXml.ReadVoucherLines(voucher));
        Assert.Equal(expected, voucher.Element("PARTYLEDGERNAME")?.Value);
    }

    [Fact]
    public async Task Export_RedeemedStoreCreditDebitsTheLiabilityAlongsideCash()
    {
        var ledgers = CreateLedgers();
        var sale = Sale.Create(
            ShopId, BuyerId, "store-credit-sale", "fixture-hash", "CREDIT-1", null, null, null,
            PaymentMethod.Cash, SoldAt, BusinessDay.InDefaultZone(SoldAt), 40m, 0m, 100m, 0m, [Goods(100m, 0m)],
            creditNoteAppliedAmount: 60m);
        var file = await RenderFile(ledgers, Sales(sale, ledgers));
        var voucher = TallyImportXml.SingleVoucher(TallyImportXml.ReadVouchers(file.Content), "Sales");

        Assert.Equal(
            [("Cash", 40m, true), ("Sales", 100m, false), ("Credit Note Liability", 60m, true)],
            TallyImportXml.ReadVoucherLines(voucher));
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task Export_PreservesTheIssuedTaxSplitAndBuyerBillReference()
#pragma warning restore CA1506
    {
        var ledgers = CreateLedgers();
        var sale = BuildSale(PaymentMethod.Credit, 0m, 105m, [Goods(100m, 5m)], BuyerId, "Current buyer");
        var taxes = new InvoiceTaxComponent[]
        {
            new(TaxComponentKind.Cgst, 2.5m, 100m, 2.5m),
            new(TaxComponentKind.Sgst, 2.5m, 100m, 2.5m),
        };
        var document = new IssuedInvoiceSnapshot(
            IssuedInvoiceSnapshot.CurrentVersion, InvoiceDocumentType.TaxInvoice, SoldAt, SaleDay, 2026, "A", sale.InvoiceNumber,
            new InvoiceSeller("Shop", "Shop", "Address", "29", "Karnataka", "29ABCDE1234F1ZW", TaxRegime.Regular),
            new InvoiceBuyer("नया & Sons", null, null, null, null, null), "29", "Karnataka", false, false,
            [new(1, "Rice", "1006", "KGS", 1m, 100m, 0m, 100m, 5m, false, taxes, 105m, GstSupplyClass.Taxable, sale.Items[0].Id)],
            new(100m, 0m, taxes, 5m, 0m, 105m), [], InvoiceSignatureMode.AuthorisedSignatory, "Recorded");
        sale.AttachInvoiceDocument(document, GstReturnMonth.Of(SaleDay));

        var file = await RenderFile(ledgers, Sales(sale, ledgers));
        var package = TallyImportXml.ReadPackage(file.Content);
        var voucher = TallyImportXml.SingleVoucher(package.Vouchers, "Sales");
        const string buyer = "नया & Sons (A123)";
        var partyLine = voucher.Elements("ALLLEDGERENTRIES.LIST").First();

        Assert.Equal(buyer, partyLine.Element("LEDGERNAME")?.Value);
        Assert.Equal("Yes", partyLine.Element("ISPARTYLEDGER")?.Value);
        Assert.Equal("-105.00", partyLine.Element("AMOUNT")?.Value);
        AssertBill(partyLine, sale.InvoiceNumber, "New Ref", "-105.00");
        Assert.Contains(("Output CGST 2.5%", 2.5m, false), TallyImportXml.ReadVoucherLines(voucher));
        Assert.Contains(("Output SGST 2.5%", 2.5m, false), TallyImportXml.ReadVoucherLines(voucher));
        Assert.Equal(("Sundry Debtors", true), TallyImportXml.ReadLedgerMasters(package.Masters)[buyer]);
        Assert.Contains(package.Masters.Descendants("LEDGER"),
            master => master.Attribute("NAME")?.Value == "Output CGST 2.5%" && master.Element("GSTDUTYHEAD")?.Value == "Central Tax");
    }

    [Fact]
    public async Task Export_PaidInterstateInvoiceRetainsFrozenGstIdentityWithOneCashPosting()
    {
        var ledgers = CreateLedgers();
        var sale = BuildSale(PaymentMethod.Cash, 118m, 0m, [Goods(100m, 18m)], BuyerId, "Current buyer");
        var taxes = new InvoiceTaxComponent[] { new(TaxComponentKind.Igst, 18m, 100m, 18m) };
        var seller = new InvoiceSeller("Shop", "Shop", "Address", "29", "Karnataka", "29ABCDE1234F1ZW", TaxRegime.Regular);
        var buyer = new InvoiceBuyer("Frozen buyer", null, null, "27ABCDE1234F1Z0", "27", "Maharashtra");
        var document = new IssuedInvoiceSnapshot(
            IssuedInvoiceSnapshot.CurrentVersion, InvoiceDocumentType.TaxInvoice, SoldAt, SaleDay, 2026, "A", sale.InvoiceNumber,
            seller, buyer, "27", "Maharashtra", true, false,
            [new(1, "Rice", "1006", "KGS", 1m, 100m, 0m, 100m, 18m, false, taxes, 118m, GstSupplyClass.Taxable, sale.Items[0].Id)],
            new(100m, 0m, taxes, 18m, 0m, 118m), [], InvoiceSignatureMode.AuthorisedSignatory, "Recorded");
        sale.AttachInvoiceDocument(document, GstReturnMonth.Of(SaleDay));

        var file = await RenderFile(ledgers, Sales(sale, ledgers));
        var voucher = TallyImportXml.SingleVoucher(TallyImportXml.ReadVouchers(file.Content), "Sales");

        Assert.Equal("Frozen buyer", voucher.Element("PARTYNAME")?.Value);
        Assert.Equal(buyer.Gstin, voucher.Element("PARTYGSTIN")?.Value);
        Assert.Equal("Maharashtra", voucher.Element("PLACEOFSUPPLY")?.Value);
        Assert.Equal(seller.Gstin, voucher.Element("CMPGSTIN")?.Value);
        Assert.Single(TallyImportXml.ReadVoucherLines(voucher), line => line == ("Cash", 118m, true));
    }

    [Fact]
    public void VoucherResolution_UsesCurrentPartyDirectoryNameAndFreezesOnlyUsedParties()
    {
        var ledgers = CreateLedgers();
        ledgers.SeedPartyDirectory([
            new TallyPartyDirectoryEntry("Customer", BuyerId, "Current buyer", null, "29", "Unregistered"),
            new TallyPartyDirectoryEntry("Supplier", ShopId, "Current supplier", null, "29", "Unregistered"),
        ]);
        var sale = BuildSale(PaymentMethod.Credit, 0m, 118m, [Goods(100m, 18m)], BuyerId, "Old buyer name");

        var voucher = Assert.Single(Sales(sale, ledgers));

        Assert.Equal("Current buyer (A123)", voucher.PartyLedger);
        Assert.Equal(voucher.PartyLedger, Assert.Single(ledgers.NewParties).LedgerName);
        Assert.Equal("Current supplier (6000)", ledgers.Party("Supplier", ShopId, "Legal name of supplier"));
    }

    [Fact]
    public void MasterDiscovery_DoesNotRequireADeletedBankMappingButVoucherDoes()
    {
        var bank = Guid.NewGuid();
        var sale = BuildSale(PaymentMethod.UPI, 118m, 0m, [Goods(100m, 18m)]);
        sale.AttachTillSettlement(Guid.NewGuid(), null, [new(ReceiptTenderMethod.Upi, 118m, null, null, null, bank)]);
        var ordinary = CreateLedgers();
        var discovery = CreateLedgers(TallyExportScope.Masters);

        var voucher = TallySalesVoucherBuilder.Sales(sale, ordinary, new Dictionary<Guid, string>());
        var masters = TallySalesVoucherBuilder.Sales(sale, discovery, new Dictionary<Guid, string>());

        Assert.True(voucher.IsError);
        Assert.Equal("TallyExport.TenderLedgerUnknown", voucher.FirstError.Code);
        Assert.False(masters.IsError);
        Assert.Contains(discovery.Masters, master => master.Name == "Sales");
    }

    [Fact]
    public async Task Export_ReturnSeparatesTheRecordedSettlementsAndVoidReversesThem()
    {
        var ledgers = CreateLedgers();
        var sale = BuildSale(PaymentMethod.Credit, 0m, 118m, [Goods(100m, 18m)], BuyerId, "Buyer");
        var entry = Return(sale);
        var voidDay = ReturnDay.AddDays(1);
        var reversal = entry with
        {
            Kind = ReturnAdjustmentEntryKind.VoidReversal,
            BusinessDate = voidDay,
            FinancialAdjustment = -128m,
            TaxableAdjustment = -100m,
            TaxAdjustment = -18m,
            NonTaxAdjustment = -10m,
            TaxComponents = [new(18m, -100m, -18m)],
            Settlements = entry.Settlements.Select(settlement => settlement with { Amount = -settlement.Amount }).ToArray(),
            VoidReason = "Entered in error",
        };
        var credit = TallySalesVoucherBuilder.Return(entry, sale, ledgers, (_, _) => "unused");
        var journal = TallySalesVoucherBuilder.Return(reversal, sale, ledgers, (_, _) => "Credit Note Liability");
        var file = await RenderFile(ledgers, [credit, journal]);
        var xml = TallyImportXml.ReadVouchers(file.Content);
        var creditXml = TallyImportXml.SingleVoucher(xml, "Credit Note");
        var voidXml = TallyImportXml.SingleVoucher(xml, "Journal");

        Assert.Equal("20260501", creditXml.Element("REFERENCEDATE")?.Value);
        Assert.Equal("20260504", voidXml.Element("REFERENCEDATE")?.Value);
        Assert.Equal($"{entry.SaleReturnId:D}-void", voidXml.Attribute("REMOTEID")?.Value);
        var postings = TallyImportXml.ReadVoucherLines(creditXml);
        Assert.Contains(("Buyer (A123)", 40m, false), postings);
        Assert.Contains(("Credit Note Liability", 30m, false), postings);
        Assert.Contains(("Customer Refunds Clearing", 58m, false), postings);
        Assert.Contains(("Sales Return Adjustments", 10m, true), postings);
        Assert.Equal(postings.Select(line => (line.Ledger, line.Amount, !line.IsDebit)), TallyImportXml.ReadVoucherLines(voidXml));
        AssertBill(creditXml.Elements("ALLLEDGERENTRIES.LIST").First(), sale.InvoiceNumber, "Agst Ref", "40.00");
    }

    [Fact]
    public async Task Export_RefusesAnUnbalancedVoucherBeforeWritingAnyFile()
    {
        var ledgers = CreateLedgers();
        var source = Sales(BuildSale(PaymentMethod.Cash, 118m, 0m, [Goods(100m, 18m)]), ledgers).Single();
        var invalid = source with { Lines = source.Lines.Where(line => line.Ledger != "Sales").ToArray() };

        var result = await Render(ledgers, [invalid]);

        Assert.True(result.IsError);
        Assert.Equal("Export.VoucherUnbalanced", result.FirstError.Code);
    }

    [Fact]
    public async Task Export_EmptySalesCreatesValidDeterministicPackage()
    {
        var ledgers = CreateLedgers();
        ledgers.Sales(0m, null);
        var validZero = BuildSale(PaymentMethod.Cash, 0m, 0m, [Goods(0m, 0m)]);
        var sales = Sales(validZero, ledgers);

        var file = await RenderFile(ledgers, sales);
        var package = TallyImportXml.ReadPackage(file.Content);

        Assert.Equal("application/zip", file.ContentType);
        Assert.Equal([TallyImportXml.MastersEntryName, TallyImportXml.VouchersEntryName], package.EntryNames);
        AssertDocument(package.Masters, "All Masters");
        AssertDocument(package.Vouchers, "Vouchers");
        Assert.Empty(package.Vouchers.Descendants("VOUCHER"));
        Assert.Equal(file.Content, (await RenderFile(ledgers, sales)).Content);
    }

    private static ReturnAdjustmentEntry Return(Sale sale) =>
        new(ReturnAdjustmentEntryKind.Return, ReturnedAt, ReturnDay, Guid.NewGuid(), "RETURN-1",
            ReturnedAt, ReturnDay, sale.Id, sale.InvoiceNumber, SoldAt, SaleDay, "Buyer", "Recorded",
            118m, 128m, 100m, 18m, 10m, [new(18m, 100m, 18m)],
            [
                new(ReturnSettlementKind.ReceivableReduction, 40m, BuyerId, null, null),
                new(ReturnSettlementKind.StoreCreditIssued, 30m, BuyerId, Guid.NewGuid(), "SC-1"),
                new(ReturnSettlementKind.ExternalRefund, 58m, BuyerId, null, null),
            ], [], null);

    private static Sale BuildSale(
        PaymentMethod method, decimal paid, decimal due, IReadOnlyList<SaleItem> items,
        Guid? customerId = null, string? customer = null) =>
        TestSales.Create(ShopId, "A/2627/000001", customerId, customer, null, method,
            SoldAt, paid, due, paid + due, items.Sum(item => item.TaxAmount), items);

    private static SaleItem Goods(decimal price, decimal rate) =>
        SaleItem.CreateGoods(ShopId, Guid.NewGuid(), Guid.NewGuid(), "Rice", "RICE-1", 1m, 0m, price, price, rate, false, false);

    private static IReadOnlyList<AccountingVoucher> Sales(Sale sale, TallyLedgerResolver ledgers)
    {
        var built = TallySalesVoucherBuilder.Sales(sale, ledgers, new Dictionary<Guid, string>());
        Assert.False(built.IsError, built.IsError ? built.FirstError.Description : null);
        return built.Value;
    }

    private static async Task<TallyExportFile> RenderFile(TallyLedgerResolver ledgers, IReadOnlyList<AccountingVoucher> vouchers)
    {
        var result = await Render(ledgers, vouchers);
        Assert.False(result.IsError, result.IsError ? result.FirstError.Description : null);
        return result.Value.File;
    }

    private static async Task<ErrorOr<TallyRenderResult>> Render(TallyLedgerResolver ledgers, IReadOnlyList<AccountingVoucher> vouchers)
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().Options);
        var sut = new TallyExportXml(new AccountingVoucherValidator(), new TallyExportTracking(db));
        var request = new TallyRenderRequest(
            ShopId, SaleDay, ReturnDay.AddDays(1), TallyExportScope.All, TallyExportMode.Full, SoldAt, null);
        var prepared = new TallyPreparedExport(ledgers, vouchers, new HashSet<string>(), []);
        return await sut.RenderAsync(request, prepared, CancellationToken.None);
    }

    private static TallyLedgerResolver CreateLedgers(TallyExportScope scope = TallyExportScope.All) =>
        new(new TallyProfileDto("ग्रीन मार्ट & Co", "AccountsOnly", "CashLedger", "Single",
            "Main Location", new Dictionary<string, string>(), 1, []), [], scope);

    internal static void AssertBill(XElement line, string number, string kind, string amount)
    {
        var bill = Assert.Single(line.Elements("BILLALLOCATIONS.LIST"));
        Assert.Equal(number, bill.Element("NAME")?.Value);
        Assert.Equal(kind, bill.Element("BILLTYPE")?.Value);
        Assert.Equal(amount, bill.Element("AMOUNT")?.Value);
    }

    private static void AssertDocument(XDocument document, string report)
    {
        Assert.Equal("ENVELOPE", document.Root?.Name.LocalName);
        Assert.Equal("Import Data", Assert.Single(document.Descendants("TALLYREQUEST")).Value);
        Assert.Equal(report, Assert.Single(document.Descendants("REPORTNAME")).Value);
        Assert.Equal("ग्रीन मार्ट & Co", Assert.Single(document.Descendants("SVCURRENTCOMPANY")).Value);
        Assert.Contains(document.Nodes().OfType<XComment>(), node => node.Value.Contains("tallyprime/1", StringComparison.Ordinal));
    }
}
