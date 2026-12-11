using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

/// <summary>The shop, business day and declared turnover band an offline invoice was issued under.</summary>
public sealed record OfflineSaleIssuingContext(Shop Shop, BusinessDay BusinessDay, AggregateTurnoverBand? TurnoverBand);

/// <summary>Reads the shop as it stood on the day an offline invoice claims it was issued.</summary>
public sealed class OfflineSaleIssuingContextReader(
    IShopRepository shopRepository,
    IBusinessClock businessClock,
    IGstFilingProfileReader filingProfileReader)
{
    /// <summary>
    /// Reads on the day the invoice was issued (the claimed time), never the day it synced. A lease that froze the
    /// seller profile already carries its band, so the filing profile is read only for a sale issued without one.
    /// </summary>
    internal async Task<ErrorOr<OfflineSaleIssuingContext>> ReadAsync(
        OfflineSalePostingRequest request,
        CancellationToken cancellationToken)
    {
        var shop = await shopRepository.GetByIdAsync(request.ShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var businessDay = businessClock.GetBusinessDay(request.Sale.SoldAt, shop.BusinessTimeZoneId);
        if (request.Lease?.SellerProfile is not null || shop.TaxRegime != TaxRegime.Regular)
        {
            return new OfflineSaleIssuingContext(shop, businessDay, TurnoverBand: null);
        }

        var filingProfile = await filingProfileReader.InForceOnAsync(shop.Id, businessDay.Date, cancellationToken);
        return new OfflineSaleIssuingContext(shop, businessDay, filingProfile?.TurnoverBand);
    }
}
