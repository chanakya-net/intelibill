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

/// <summary>
/// Takes the shared shop profile lock and captures the seller profile, sale instant, business day,
/// tax-profile revision and invoice series a sale is posted under.
/// </summary>
public sealed class SalePostingContextReader(
    IShopRepository shopRepository,
    IMembershipAuthorityRepository membershipAuthority,
    IBusinessClock businessClock,
    IGstFilingProfileReader gstFilingProfileReader)
{
    internal sealed record SalePostingContext(
        InvoiceSellerProfile SellerProfile,
        DateTimeOffset SoldAt,
        BusinessDay BusinessDay,
        FiscalYear FiscalYear,
        InvoiceSeriesKey Series,
        int TaxProfileRevision,
        int? GstConversionRevision)
    {
        public SalesGstMode SalesGstMode => SalesGstPolicy.From(SellerProfile.Seller.TaxRegime);
    }

    internal async Task<ErrorOr<SalePostingContext>> LockShopAndCapturePostingContextAsync(
        RecordSaleCommand command,
        CancellationToken cancellationToken)
    {
        // Shared shop lock serializes online issuance against exclusive owner tax-profile writes.
        var shopLock = await membershipAuthority.TryLockShopAsync(command.ShopId, forShare: true, cancellationToken);
        if (shopLock == RowLockOutcome.TimedOut)
        {
            return Errors.Licence.Busy;
        }

        if (shopLock == RowLockOutcome.NotFound)
        {
            return Errors.Shop.ShopNotFound;
        }

        // Reload after acquiring the shared shop lock so revision and regime reflect the latest committed save.
        var shop = await shopRepository.GetCurrentForSetupAsync(command.ShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        if (command.ExpectedTaxProfileRevision.HasValue
            && command.ExpectedTaxProfileRevision.Value != shop.TaxProfileRevision)
        {
            return Errors.Sale.TaxProfileChanged;
        }

        if (!command.ExpectedTaxProfileRevision.HasValue && shop.GstConversionRevision.HasValue)
        {
            return Errors.Sale.TaxProfileChanged;
        }

        var soldAt = businessClock.UtcNow;
        var businessDay = businessClock.GetBusinessDay(soldAt, shop.BusinessTimeZoneId);
        var filingProfile = shop.TaxRegime == TaxRegime.Regular
            ? await gstFilingProfileReader.InForceOnAsync(shop.Id, businessDay.Date, cancellationToken)
            : null;

        var sellerProfileOrError = InvoiceSellerProfileCapture.Capture(shop, filingProfile?.TurnoverBand);
        if (sellerProfileOrError.IsError)
        {
            return sellerProfileOrError.Errors;
        }

        var sellerProfile = sellerProfileOrError.Value;
        var fiscalYear = FiscalYear.ForBusinessDate(businessDay.Date);
        var series = new InvoiceSeriesKey(
            shop.Id,
            shop.SellerRegistrationKey,
            sellerProfile.SeriesCode,
            fiscalYear,
            DocumentNature.Invoice);
        return new SalePostingContext(
            sellerProfile,
            soldAt,
            businessDay,
            fiscalYear,
            series,
            shop.TaxProfileRevision,
            shop.GstConversionRevision);
    }
}
