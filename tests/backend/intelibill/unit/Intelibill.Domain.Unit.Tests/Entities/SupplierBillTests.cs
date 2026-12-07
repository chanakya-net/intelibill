using ErrorOr;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.Entities;

public sealed class SupplierBillTests
{
    private static readonly DateOnly BookingDate = new(2026, 4, 2);
    private static readonly DateTimeOffset CreatedAt = new(2026, 4, 2, 4, 0, 0, TimeSpan.Zero);
    private static readonly Guid Actor = Guid.NewGuid();
    private const string Gstin = "29ABCDE1234F1ZW";

    [Fact]
    public void Record_FreezesDocumentIdentityAndFiscalYearFromSupplierDate()
    {
        var bill = Record().Value;

        Assert.Equal("INV/0012", bill.SupplierDocumentNumber);
        Assert.Equal("INV12", bill.SupplierDocumentNumberKey);
        Assert.Equal(new DateOnly(2025, 4, 1), bill.FiscalYearStart);
        Assert.Equal(202604, bill.ReturnPeriod);
        Assert.Equal("Legal supplier name", bill.SupplierLegalName);
        Assert.Equal(118m, bill.PayableAmount);
    }

    [Fact]
    public void Record_CreditNoteUsesSignedPayableAndReversalRestoresInwardAmounts()
    {
        var supplier = CreateSupplier();
        var originalBill = Record(supplier: supplier).Value;
        var bill = Record(supplier: supplier, input: Input() with { DocumentType = SupplierBillDocumentType.CreditNote },
            originalBill: originalBill).Value;
        var originalRows = GstInwardLineProjector.ForSupplierBill(bill);
        var original = Assert.Single(originalRows);
        var reversal = Assert.Single(GstInwardLineProjector.ForReversal(originalRows, new DateOnly(2026, 5, 1),
            new GstReturnMonth(202605), Actor, CreatedAt.AddDays(30)));

        Assert.Equal(-118m, bill.PayableAmount);
        Assert.Equal(-118m, original.DocumentValue);
        Assert.Equal(-9m, original.ItcCgst);
        Assert.Equal(-1m, original.Quantity);
        Assert.Equal(originalBill.SupplierDocumentNumber, original.OriginalDocNumber);
        Assert.Equal(original.Id, reversal.ReversesLineId);
        Assert.Equal(118m, reversal.DocumentValue);
        Assert.Equal(9m, reversal.ItcCgst);
        Assert.Equal(1m, reversal.Quantity);
        Assert.Equal(202605, reversal.ReturnPeriod);
        Assert.Equal(new DateOnly(2026, 5, 1), reversal.BookingDate);
    }

    [Fact]
    public void Record_CompositionRecipientCannotTakeInputCredit()
    {
        var bill = Record(input: Input() with { RecipientTaxRegime = TaxRegime.Composition }).Value;

        var line = Assert.Single(bill.Lines);
        Assert.Equal(ItcEligibility.IneligibleOther, line.ItcEligibility);
        Assert.Equal(0m, line.ItcCgst);
        Assert.Equal(9m, line.Cgst);
    }

    [Fact]
    public void Record_ReverseChargeRetainsLiabilityWhenSelfInvoiceDateIsMissing()
    {
        var supplier = CreateSupplier(SupplierRegistrationType.Unregistered);
        var bill = Record(supplier: supplier, input: Input() with
        {
            ReverseCharge = true,
            DocumentTotal = 100m,
            ExternalSelfInvoiceNumber = " SI/42 ",
        }, line: Line() with
        {
            CessRatePercent = 2m,
            Tax = new GstInwardTaxAmounts(0, 9m, 9m, 2m),
        }).Value;
        var line = Assert.Single(GstInwardLineProjector.ForSupplierBill(bill));

        Assert.Equal(100m, bill.PayableAmount);
        Assert.Equal(9m, line.Cgst);
        Assert.Equal(2m, line.Cess);
        Assert.Equal("SI/42", bill.ExternalSelfInvoiceNumber);
        Assert.Null(bill.ExternalSelfInvoiceDate);
    }

    [Fact]
    public void Record_RefusesIncorrectDocumentTotal()
    {
        Assert.Equal("SupplierBill.TotalMismatch", Record(input: Input() with { DocumentTotal = 117m }).FirstError.Code);
    }

    [Fact]
    public void Record_RefusesInvoiceReferenceFromAnotherSupplier()
    {
        var invoice = Record().Value;
        var result = Record(input: Input() with { DocumentType = SupplierBillDocumentType.CreditNote }, originalBill: invoice);

        Assert.Equal("SupplierBill.OriginalBillInvalid", result.FirstError.Code);
    }

    [Fact]
    public void Record_RefusesNotePlaceOfSupplyThatDiffersFromItsInvoice()
    {
        var supplier = CreateSupplier();
        var invoice = Record(supplier: supplier).Value;
        var note = Input() with { DocumentType = SupplierBillDocumentType.CreditNote, PlaceOfSupplyStateCode = "27" };

        var result = Record(supplier: supplier, input: note, originalBill: invoice);

        Assert.Equal("SupplierBill.PlaceOfSupplyMismatch", result.FirstError.Code);
    }

    [Fact]
    public void Record_RefusesAnOverrideOverOneRupee()
    {
        var line = Line() with { Tax = new GstInwardTaxAmounts(0, 9.51m, 9.50m, 0) };

        Assert.Equal("SupplierBill.TaxOverrideOutOfTolerance", Record(line: line).FirstError.Code);
    }

    [Fact]
    public void Record_RefusesReceiptLinkedLineWithoutItemId()
    {
        var input = Input() with { Source = SupplierBillSource.ReceiptLots };
        var line = Line() with { ReceiptValueId = Guid.NewGuid(), ItemId = null };

        Assert.Equal("SupplierBill.LineInvalid", Record(input: input, line: line).FirstError.Code);
    }

    [Fact]
    public void Void_RecordsActorAndReasonExactlyOnce()
    {
        var bill = Record().Value;
        var voidedAt = CreatedAt.AddHours(1);

        Assert.False(bill.Void(" Wrong invoice ", Actor, voidedAt).IsError);
        Assert.Equal(SupplierBillStatus.Voided, bill.Status);
        Assert.Equal(Actor, bill.VoidedBy);
        Assert.Equal(voidedAt, bill.VoidedAt);
        Assert.Equal("Wrong invoice", bill.VoidReason);
        Assert.Equal("SupplierBill.AlreadyVoided", bill.Void(" Another reason ", Guid.NewGuid(), voidedAt).FirstError.Code);
    }

    private static ErrorOr<SupplierBill> Record(
        Supplier? supplier = null,
        SupplierBillInput? input = null,
        SupplierBillLineInput? line = null,
        SupplierBill? originalBill = null) =>
        SupplierBill.Record(supplier ?? CreateSupplier(), input ?? Input(), [line ?? Line()], originalBill, Actor, CreatedAt);

    private static SupplierBillInput Input() => new(
        SupplierBillDocumentType.Invoice,
        SupplierBillSource.Standalone,
        " INV/0012 ",
        new DateOnly(2026, 3, 31),
        BookingDate,
        new GstReturnMonth(202604),
        TaxRegime.Regular,
        Gstin,
        "29",
        null,
        false,
        0m,
        118m,
        null);

    private static SupplierBillLineInput Line() => new(
        null,
        null,
        null,
        "Hardware",
        "8471",
        "NOS",
        1m,
        GstSupplyClass.Taxable,
        100m,
        18m,
        0m,
        new GstInwardTaxAmounts(0, 9m, 9m, 0),
        ItcEligibility.Eligible,
        ItcNature.Inputs);

    private static Supplier CreateSupplier(SupplierRegistrationType registrationType = SupplierRegistrationType.Regular)
    {
        var gstin = registrationType == SupplierRegistrationType.Unregistered ? null : Gstin;
        var profile = SupplierGstProfile.Create(registrationType, gstin, "29", pan: null, legalName: "Legal supplier name");
        Assert.False(profile.IsError);
        return Supplier.Create(Guid.NewGuid(), "Supplier", null, null, new(null, null, null), profile.Value, true, false);
    }
}
