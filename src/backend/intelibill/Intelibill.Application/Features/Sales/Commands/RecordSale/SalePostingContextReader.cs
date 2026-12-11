using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Commands.RecordSale;

/// <summary>Captures the seller profile, sale instant, business day and invoice series a sale is posted under.</summary>
public sealed class SalePostingContextReader(
    IShopRepository shopRepository,
    IBusinessClock businessClock,
    IGstFilingProfileReader gstFilingProfileReader)
{
    internal sealed record SalePostingContext(
        InvoiceSellerProfile SellerProfile,
        DateTimeOffset SoldAt,
        BusinessDay BusinessDay,
        FiscalYear FiscalYear,
        InvoiceSeriesKey Series)
    {
        public SalesGstMode SalesGstMode => SalesGstPolicy.From(SellerProfile.Seller.TaxRegime);
    }

    internal async Task<ErrorOr<SalePostingContext>> CapturePostingContextAsync(
        RecordSaleCommand command,
        CancellationToken cancellationToken)
    {
        // Refused before a number is taken: an undeclared or unsupported profile issues nothing.
        var shop = await shopRepository.GetByIdAsync(command.ShopId, cancellationToken);
        if (shop is null)
            return Errors.Shop.ShopNotFound;

        var soldAt = businessClock.UtcNow;
        var businessDay = businessClock.GetBusinessDay(soldAt, shop.BusinessTimeZoneId);
        var filingProfile = shop.TaxRegime == TaxRegime.Regular
            ? await gstFilingProfileReader.InForceOnAsync(shop.Id, businessDay.Date, cancellationToken)
            : null;

        var sellerProfileOrError = InvoiceSellerProfileCapture.Capture(shop, filingProfile?.TurnoverBand);
        if (sellerProfileOrError.IsError)
            return sellerProfileOrError.Errors;

        var sellerProfile = sellerProfileOrError.Value;
        var fiscalYear = FiscalYear.ForBusinessDate(businessDay.Date);
        var series = new InvoiceSeriesKey(
            shop.Id,
            shop.SellerRegistrationKey,
            sellerProfile.SeriesCode,
            fiscalYear,
            DocumentNature.Invoice);
        return new SalePostingContext(sellerProfile, soldAt, businessDay, fiscalYear, series);
    }
}
