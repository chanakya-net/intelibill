using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.Entities;

public class SaleReturnGstCreditNoteTests
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SaleId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid SaleItemId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ActorId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly DateOnly ReturnDate = new(2026, 11, 10);
    private static readonly DateTimeOffset ReturnAt = new(2026, 11, 10, 10, 0, 0, TimeSpan.Zero);
    private static readonly GstReturnMonth ReturnMonth = GstReturnMonth.Of(ReturnDate);

    private static readonly InvoiceSeller RegularSeller = new(
        "Main Shop Pvt Ltd",
        "Main Shop",
        "42 MG Road, Bengaluru",
        "29",
        "Karnataka",
        "29AAPFU0939F1ZR",
        TaxRegime.Regular);

    private static readonly InvoiceBuyer WalkInBuyer = new("Ravi", "9876543210", null, null, null, null);

    [Fact]
    public void AttachCreditNote_AfterPosting_AttachesSnapshotAndProjectsNegativeLedgerRows()
    {
        var saleReturn = CreatePostedReturn(taxable: 100m, tax: 18m);
        var snapshot = CreateSnapshot(taxable: 100m, cgst: 9m, sgst: 9m);

        var result = saleReturn.AttachCreditNote(snapshot, ReturnMonth);

        Assert.False(result.IsError);
        Assert.Equal("CN/2627/000001", saleReturn.CreditNoteNumber);
        Assert.Equal(2026, saleReturn.CreditNoteFiscalYearStart);
        Assert.Equal(GstCreditNoteStatus.Issued, saleReturn.CreditNoteStatus);
        Assert.Equal(202611, saleReturn.CreditNoteReturnPeriod);
        Assert.Equal(snapshot, saleReturn.CreditNoteDocument);

        var row = Assert.Single(saleReturn.GstOutwardLines);
        Assert.Equal(GstDocumentKind.CreditNote, row.DocKind);
        Assert.Equal(GstLedgerEntryKind.Original, row.EntryKind);
        Assert.Null(row.ReversesLineId);
        Assert.Equal(saleReturn.Id, row.SaleReturnId);
        Assert.Null(row.SaleId);
        Assert.Equal(-1m, row.Quantity);
        Assert.Equal(-100m, row.TaxableValue);
        Assert.Equal(-9m, row.Cgst);
        Assert.Equal(-9m, row.SgstUtgst);
        Assert.Equal(0m, row.Igst);
        Assert.Equal(-118m, row.InvoiceValue);
        Assert.Equal("A/2627/000001", row.OriginalDocNumber);
        Assert.Equal(new DateOnly(2026, 11, 4), row.OriginalDocDate);
    }

    [Fact]
    public void AttachCreditNote_Twice_ReturnsCreditNoteAlreadyIssued()
    {
        var saleReturn = CreatePostedReturn(taxable: 100m, tax: 18m);
        var snapshot = CreateSnapshot(taxable: 100m, cgst: 9m, sgst: 9m);
        Assert.False(saleReturn.AttachCreditNote(snapshot, ReturnMonth).IsError);

        var second = saleReturn.AttachCreditNote(snapshot, ReturnMonth);

        Assert.True(second.IsError);
        Assert.Equal(Errors.Sale.CreditNoteAlreadyIssued.Code, second.FirstError.Code);
    }

    [Fact]
    public void AttachCreditNote_BeforePostingAccounting_ReturnsDoesNotMatchReturn()
    {
        var saleReturn = CreateUnpostedReturn();
        var snapshot = CreateSnapshot(taxable: 100m, cgst: 9m, sgst: 9m);

        var result = saleReturn.AttachCreditNote(snapshot, ReturnMonth);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.CreditNoteDoesNotMatchReturn.Code, result.FirstError.Code);
    }

    [Fact]
    public void AttachCreditNote_WhenTotalsDoNotMatchReturn_ReturnsDoesNotMatchReturn()
    {
        var saleReturn = CreatePostedReturn(taxable: 100m, tax: 18m);
        var mismatched = CreateSnapshot(taxable: 50m, cgst: 4.50m, sgst: 4.50m);

        var result = saleReturn.AttachCreditNote(mismatched, ReturnMonth);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.CreditNoteDoesNotMatchReturn.Code, result.FirstError.Code);
    }

    [Fact]
    public void Void_WithAttachedCreditNote_MarksCancelledAndAppendsPositiveCancellationRowsInOriginalPeriod()
    {
        var saleReturn = CreatePostedReturn(taxable: 100m, tax: 18m);
        var snapshot = CreateSnapshot(taxable: 100m, cgst: 9m, sgst: 9m);
        Assert.False(saleReturn.AttachCreditNote(snapshot, ReturnMonth).IsError);
        var originalRow = Assert.Single(saleReturn.GstOutwardLines);

        var voidResult = saleReturn.Void(
            new DateTimeOffset(2026, 12, 2, 11, 0, 0, TimeSpan.Zero),
            new DateOnly(2026, 12, 2),
            ActorId,
            "Entered in error");

        Assert.False(voidResult.IsError);
        Assert.Equal(GstCreditNoteStatus.Cancelled, saleReturn.CreditNoteStatus);
        Assert.Equal(2, saleReturn.GstOutwardLines.Count);

        var cancellation = saleReturn.GstOutwardLines[1];
        Assert.Equal(GstDocumentKind.CreditNote, cancellation.DocKind);
        Assert.Equal(GstLedgerEntryKind.Cancellation, cancellation.EntryKind);
        Assert.Equal(originalRow.Id, cancellation.ReversesLineId);
        Assert.Equal(originalRow.ReturnPeriod, cancellation.ReturnPeriod);
        Assert.Equal(1m, cancellation.Quantity);
        Assert.Equal(100m, cancellation.TaxableValue);
        Assert.Equal(9m, cancellation.Cgst);
        Assert.Equal(9m, cancellation.SgstUtgst);
        Assert.Equal(118m, cancellation.InvoiceValue);
        Assert.Equal(0m, saleReturn.GstOutwardLines.Sum(l => l.TaxableValue));
        Assert.Equal(0m, saleReturn.GstOutwardLines.Sum(l => l.Cgst));
        Assert.Equal(0m, saleReturn.GstOutwardLines.Sum(l => l.SgstUtgst));
    }

    [Fact]
    public void Shop_CreditNoteSeries_DefaultsToCnAndMustDifferFromInvoiceSeries()
    {
        var shop = Shop.Create("Main Shop", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        Assert.Equal("CN", shop.CreditNoteSeriesCode);

        var sameAsInvoice = shop.ChooseCreditNoteSeries("A");
        Assert.True(sameAsInvoice.IsError);
        Assert.Equal(Errors.TaxProfile.SeriesCodesMustDiffer.Code, sameAsInvoice.FirstError.Code);

        var invalid = shop.ChooseCreditNoteSeries("TOOLONG");
        Assert.True(invalid.IsError);
        Assert.Equal(Errors.TaxProfile.CreditNoteSeriesCodeInvalid.Code, invalid.FirstError.Code);

        var ok = shop.ChooseCreditNoteSeries("cr1");
        Assert.False(ok.IsError);
        Assert.Equal("CR1", shop.CreditNoteSeriesCode);

        var declaredConflict = shop.DeclareTaxProfile(
            "Main Shop Pvt Ltd",
            "29",
            TaxRegime.Regular,
            "29AAPFU0939F1ZR",
            "CR1",
            EInvoiceStatus.BelowThreshold,
            ActorId,
            ReturnAt);
        Assert.True(declaredConflict.IsError);
        Assert.Equal(Errors.TaxProfile.SeriesCodesMustDiffer.Code, declaredConflict.FirstError.Code);

        var declaredAtomic = shop.DeclareTaxProfile(
            "Main Shop Pvt Ltd",
            "29",
            TaxRegime.Regular,
            "29AAPFU0939F1ZR",
            "CR1",
            EInvoiceStatus.BelowThreshold,
            ActorId,
            ReturnAt,
            creditNoteSeriesCode: "CN2");
        Assert.False(declaredAtomic.IsError);
        Assert.Equal("CR1", shop.InvoiceSeriesCode);
        Assert.Equal("CN2", shop.CreditNoteSeriesCode);
    }

    [Fact]
    public void InvoiceSequence_Open_StoresDocumentNature()
    {
        var inv = InvoiceSequence.Open(ShopId, "29AAPFU0939F1ZR", "A", new FiscalYear(2026));
        var cn = InvoiceSequence.Open(ShopId, "29AAPFU0939F1ZR", "CN", new FiscalYear(2026), DocumentNature.CreditNote);

        Assert.Equal(DocumentNature.Invoice, inv.Nature);
        Assert.Equal(DocumentNature.CreditNote, cn.Nature);
    }

    [Fact]
    public void GstOutwardProjection_ForCreditNote_InterstateAndChandigarhUtgst_ProjectsExpectedHeads()
    {
        var interstateNote = new IssuedCreditNoteSnapshot(
            IssuedCreditNoteSnapshot.CurrentVersion,
            DocumentNature.CreditNote,
            ReturnAt,
            ReturnDate,
            2026,
            "CN",
            "CN/2627/000002",
            RegularSeller,
            new InvoiceBuyer("Buyer Pvt Ltd", "9123456780", "Chennai", "33AABCT1332L1ZL", "33", "Tamil Nadu"),
            "33",
            "Tamil Nadu",
            IsInterstate: true,
            ReverseCharge: false,
            new OriginalInvoiceReference("A/2627/000002", new DateOnly(2026, 11, 4), InvoiceDocumentType.TaxInvoice, 2026, 118m),
            CreditNoteReason.SalesReturn,
            [
                new CreditNoteDocumentLine(
                    1,
                    1,
                    SaleItemId,
                    "Steel Bottle",
                    "7323",
                    "NOS",
                    1m,
                    100m,
                    18m,
                    GstSupplyClass.Taxable,
                    [new InvoiceTaxComponent(TaxComponentKind.Igst, 18m, 100m, 18m)],
                    118m),
            ],
            new CreditNoteTotals(100m, 0m, [new InvoiceTaxComponent(TaxComponentKind.Igst, 18m, 100m, 18m)], 18m, 118m),
            "per-line-tax-split/1");

        var interstateRow = Assert.Single(GstOutwardProjection.ForCreditNote(ShopId, Guid.NewGuid(), interstateNote, ReturnMonth));
        Assert.True(interstateRow.IsInterstate);
        Assert.Equal(GstBuyerRegistrationType.Regular, interstateRow.BuyerRegType);
        Assert.Equal(-18m, interstateRow.Igst);
        Assert.Equal(0m, interstateRow.Cgst);
        Assert.Equal(0m, interstateRow.SgstUtgst);

        var utSeller = RegularSeller with { StateCode = "04", StateName = "Chandigarh", Gstin = "04AAPFU0939F1Z3" };
        var utNote = CreateSnapshot(taxable: 100m, cgst: 9m, sgst: 9m, seller: utSeller, isUt: true);
        var utRow = Assert.Single(GstOutwardProjection.ForCreditNote(ShopId, Guid.NewGuid(), utNote, ReturnMonth));
        Assert.True(utRow.IsUnionTerritoryTax);
        Assert.Equal(-9m, utRow.Cgst);
        Assert.Equal(-9m, utRow.SgstUtgst);
        Assert.Equal(0m, utRow.Igst);
    }

    private static SaleReturn CreateUnpostedReturn(decimal taxable = 100m, decimal tax = 18m)
    {
        var refund = taxable + tax;
        var line = new SaleReturnLineInput(
            ShopId,
            SaleItemId,
            1m,
            SaleReturnCondition.Restockable,
            80m,
            100m,
            18m,
            false,
            refund,
            refund,
            taxable,
            tax,
            null);
        return SaleReturn.Record(
            ShopId,
            SaleId,
            "RET-20261110-0001",
            ReturnAt,
            new BusinessDay(ReturnDate, BusinessTimeZones.DefaultId),
            ActorId,
            null,
            refund,
            0m,
            refund,
            ReturnPayoutDestination.Refund,
            taxable,
            tax,
            null,
            null,
            [line]).Value;
    }

    private static SaleReturn CreatePostedReturn(decimal taxable, decimal tax)
    {
        var saleReturn = CreateUnpostedReturn(taxable, tax);
        var snapshot = ReturnAccountingSnapshot.Create(
            "proportional-line-tax/1",
            [new ReturnLineAccounting(SaleItemId, taxable, tax, 0m)],
            [new ReturnSettlementInput(ReturnSettlementKind.ExternalRefund, taxable + tax)]).Value;
        var posted = saleReturn.PostAccounting(snapshot);
        Assert.False(posted.IsError);
        return saleReturn;
    }

    private static IssuedCreditNoteSnapshot CreateSnapshot(
        decimal taxable,
        decimal cgst,
        decimal sgst,
        InvoiceSeller? seller = null,
        bool isUt = false)
    {
        var secondKind = isUt ? TaxComponentKind.Utgst : TaxComponentKind.Sgst;
        var components = new List<InvoiceTaxComponent>
        {
            new(TaxComponentKind.Cgst, 9m, taxable, cgst),
            new(secondKind, 9m, taxable, sgst),
        };
        var totalTax = cgst + sgst;
        var actualSeller = seller ?? RegularSeller;
        return new IssuedCreditNoteSnapshot(
            IssuedCreditNoteSnapshot.CurrentVersion,
            DocumentNature.CreditNote,
            ReturnAt,
            ReturnDate,
            2026,
            "CN",
            "CN/2627/000001",
            actualSeller,
            WalkInBuyer,
            actualSeller.StateCode,
            actualSeller.StateName,
            IsInterstate: false,
            ReverseCharge: false,
            new OriginalInvoiceReference(
                "A/2627/000001",
                new DateOnly(2026, 11, 4),
                InvoiceDocumentType.TaxInvoice,
                2026,
                taxable + totalTax),
            CreditNoteReason.SalesReturn,
            [
                new CreditNoteDocumentLine(
                    1,
                    1,
                    SaleItemId,
                    "Steel Bottle",
                    "7323",
                    "NOS",
                    1m,
                    taxable,
                    18m,
                    GstSupplyClass.Taxable,
                    components,
                    taxable + totalTax),
            ],
            new CreditNoteTotals(taxable, 0m, components, totalTax, taxable + totalTax),
            "per-line-tax-split/1");
    }
}
