using Intelibill.Application.Features.SupplierBills;
using Intelibill.Application.Features.SupplierBills.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Unit.Tests.Features.SupplierBills;

public sealed class SupplierBillAssemblerTests
{
    private static readonly DateOnly BookingDate = new(2026, 4, 1);

    [Fact]
    public void ReverseCharge_CapturesTaxAndCessWithoutIncreasingTheDocumentTotal()
    {
        var (shop, supplier, request) = CreateSut();
        var draft = SupplierBillAssembler.Assemble(
            request with { ReverseCharge = true }, shop, supplier, null, BookingDate, SupplierBillPayableEffect.NotPosted);

        Assert.False(draft.IsError);
        Assert.Equal(100m, draft.Value.ComputedDocumentTotal);
        Assert.Equal(new GstInwardTaxAmounts(0m, 9m, 9m, 2m), Assert.Single(draft.Value.Lines).Tax);
    }

    [Fact]
    public void LocalOddPaisa_StaysOnCentralTaxWhenMatchingPrintedOverride()
    {
        var (shop, supplier, request) = CreateSut();
        var line = request.Lines[0] with { TaxOverride = 18.01m, CessRatePercent = 0m };
        var draft = SupplierBillAssembler.Assemble(
            request with { Lines = [line] }, shop, supplier, null, BookingDate, SupplierBillPayableEffect.NotPosted);

        Assert.False(draft.IsError);
        Assert.Equal(118.01m, draft.Value.ComputedDocumentTotal);
        Assert.Equal(new GstInwardTaxAmounts(0m, 9.01m, 9m, 0m), Assert.Single(draft.Value.Lines).Tax);
    }

    [Fact]
    public void PrintedOverrideOutsideTolerance_RefusesPreviewAndRecord()
    {
        var (shop, supplier, request) = CreateSut();
        var line = request.Lines[0] with { TaxOverride = 19.01m };
        var draft = SupplierBillAssembler.Assemble(
            request with { Lines = [line] }, shop, supplier, null, BookingDate, SupplierBillPayableEffect.NotPosted);

        Assert.True(draft.IsError);
        Assert.Equal("SupplierBill.TaxOverrideOutOfTolerance", draft.FirstError.Code);
    }

    [Fact]
    public void ReceiptLinkedLine_DerivesItemIdFromLinkedReceiptWhenOmitted()
    {
        var (shop, supplier, request) = CreateSut();
        var itemId = Guid.NewGuid();
        var lot = PurchaseReceiptValue.Create(
            shop.Id, Guid.NewGuid(), itemId, supplier.Id, 1m, 120m, "LOT-1", DateTimeOffset.UnixEpoch, Guid.NewGuid());
        Assert.False(lot.IsError);

        var line = request.Lines[0] with { ReceiptValueId = lot.Value.Id, ItemId = null };
        var draft = SupplierBillAssembler.Assemble(
            request with { Lines = [line] },
            shop,
            supplier,
            null,
            BookingDate,
            SupplierBillPayableEffect.NotPosted,
            [lot.Value]);

        Assert.False(draft.IsError);
        var assembled = Assert.Single(draft.Value.Lines);
        Assert.Equal(lot.Value.Id, assembled.ReceiptValueId);
        Assert.Equal(itemId, assembled.ItemId);
    }

    private static (Shop Shop, Supplier Supplier, SupplierBillRequest Request) CreateSut()
    {
        var shop = Shop.Create("Shop", "Address", "Bengaluru", "Karnataka", "560001", null, null, null);
        var profile = shop.DeclareTaxProfile(
            null, "29", TaxRegime.Regular, "29AAPFU0939F1ZR", null, EInvoiceStatus.BelowThreshold,
            Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        Assert.False(profile.IsError);
        var gst = SupplierGstProfile.Create(SupplierRegistrationType.Regular, "29AAPFU0939F1ZR", "29", null, "Supplier");
        Assert.False(gst.IsError);
        var supplier = Supplier.Create(shop.Id, "Supplier", null, null, new(null, null, null), gst.Value, true, false);
        var line = new SupplierBillLineRequest(
            null, null, null, "Goods", "1006", "NOS", 1m, GstSupplyClass.Taxable, 100m, 18m, 2m, null,
            ItcEligibility.Eligible, ItcNature.Inputs);
        var request = new SupplierBillRequest(
            supplier.Id, SupplierBillDocumentType.Invoice, "INV/1", BookingDate, BookingDate, null, false, null,
            0m, 120m, null, [line]);
        return (shop, supplier, request);
    }
}
