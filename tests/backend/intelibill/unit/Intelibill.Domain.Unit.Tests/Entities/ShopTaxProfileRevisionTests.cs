using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Unit.Tests.Entities;

public sealed class ShopTaxProfileRevisionTests
{
    private const string ValidGstin = "29AAPFU0939F1ZR";

    [Fact]
    public void DeclareTaxProfile_IncrementsRevisionOnlyOnMaterialChange()
    {
        var shop = CreateShop();
        var actorId = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 6, 10, 10, 0, 0, TimeSpan.Zero);

        Assert.Equal(0, shop.TaxProfileRevision);

        var first = shop.DeclareTaxProfile("Shop Legal", "29", TaxRegime.Unregistered, null, "A", EInvoiceStatus.NotAttested, actorId, now);
        Assert.False(first.IsError);
        Assert.Equal(1, shop.TaxProfileRevision);
        Assert.Null(shop.GstConversionRevision);

        // Equivalent save leaves revision intact.
        var repeat = shop.DeclareTaxProfile(
            "Shop Legal",
            "29",
            TaxRegime.Unregistered,
            null,
            "A",
            EInvoiceStatus.NotAttested,
            actorId,
            now.AddMinutes(5));
        Assert.False(repeat.IsError);
        Assert.Equal(1, shop.TaxProfileRevision);

        // Transitioning Unregistered -> Regular increments revision, sets activation instant and conversion revision.
        shop.StartOfflineCutoverDrain(now.AddMinutes(10));
        var activatedAt = now.AddHours(1);
        var activate = shop.DeclareTaxProfile(
            "Shop Legal",
            "29",
            TaxRegime.Regular,
            ValidGstin,
            "G",
            EInvoiceStatus.BelowThreshold,
            actorId,
            activatedAt);
        Assert.False(activate.IsError);
        Assert.Equal(2, shop.TaxProfileRevision);
        Assert.Equal(2, shop.GstConversionRevision);
        Assert.Equal(activatedAt, shop.TaxProfileActivatedAt);
        Assert.Null(shop.OfflineCutoverDrainStartedAt);

        // Stale cancellation cannot undo committed activation.
        Assert.False(shop.CancelOfflineCutoverDrain());
        Assert.Equal(TaxRegime.Regular, shop.TaxRegime);
        Assert.Equal(activatedAt, shop.TaxProfileActivatedAt);
    }

    [Fact]
    public void DeclareTaxProfile_RejectsReservedInternalSeriesCodePdn()
    {
        var shop = CreateShop();
        var now = DateTimeOffset.UtcNow;

        var invoicePdn = shop.DeclareTaxProfile(
            "Shop",
            "29",
            TaxRegime.Regular,
            ValidGstin,
            "PDN",
            EInvoiceStatus.BelowThreshold,
            Guid.NewGuid(),
            now);
        Assert.True(invoicePdn.IsError);
        Assert.Equal(Errors.TaxProfile.InvoiceSeriesCodeInvalid.Code, invoicePdn.FirstError.Code);

        var cnPdn = shop.DeclareTaxProfile(
            "Shop",
            "29",
            TaxRegime.Regular,
            ValidGstin,
            "G",
            EInvoiceStatus.BelowThreshold,
            Guid.NewGuid(),
            now,
            "PDN");
        Assert.True(cnPdn.IsError);
        Assert.Equal(Errors.TaxProfile.CreditNoteSeriesCodeInvalid.Code, cnPdn.FirstError.Code);
    }

    [Fact]
    public void RequiresSalesGstReviewFor_AppliesOnlyToConvertedShopsUntilCurrentRevisionApproved()
    {
        var directRegistered = CreateShop();
        Assert.False(
            directRegistered.DeclareTaxProfile(
                "Shop",
                "29",
                TaxRegime.Regular,
                ValidGstin,
                "A",
                EInvoiceStatus.BelowThreshold,
                Guid.NewGuid(),
                DateTimeOffset.UtcNow).IsError);
        Assert.Null(directRegistered.GstConversionRevision);
        Assert.False(directRegistered.RequiresSalesGstReviewFor(null));

        var converted = CreateShop();
        var actorId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        Assert.False(
            converted.DeclareTaxProfile("Shop", "29", TaxRegime.Unregistered, null, "A", EInvoiceStatus.NotAttested, actorId, now).IsError);
        Assert.False(
            converted.DeclareTaxProfile(
                "Shop",
                "29",
                TaxRegime.Regular,
                ValidGstin,
                "G",
                EInvoiceStatus.BelowThreshold,
                actorId,
                now.AddHours(1)).IsError);

        Assert.True(converted.RequiresSalesGstReviewFor(null));
        Assert.True(converted.RequiresSalesGstReviewFor(1));
        Assert.False(converted.RequiresSalesGstReviewFor(converted.GstConversionRevision));
    }

    private static Shop CreateShop() =>
        Shop.Create("Main Shop", "12 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
}
