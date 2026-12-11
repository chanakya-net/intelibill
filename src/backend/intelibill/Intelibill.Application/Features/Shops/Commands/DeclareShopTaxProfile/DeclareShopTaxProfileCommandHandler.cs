using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Shops.DTOs;
using Intelibill.Application.Features.Shops.OfflineCutover;
using Intelibill.Application.Features.Shops.Setup;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using DomainErrors = Intelibill.Domain.Common.Errors;

namespace Intelibill.Application.Features.Shops.Commands.DeclareShopTaxProfile;

public sealed class DeclareShopTaxProfileCommandHandler(
    ShopSetupAccess access,
    IBankAccountRepository banks,
    IInvoiceLeaseRepository leases,
    IInvoiceNumberAllocator invoiceNumberAllocator,
    IBusinessClock businessClock,
    TimeProvider clock,
    IShopUpdatesNotifier updates)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<ShopDetailsDto>> HandleAsync(DeclareShopTaxProfileCommand command, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var result = await access.WriteAsync<ShopDetailsDto>(
            command.Session,
            command.UserId,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            async (shop, lease, token) =>
            {
                var accounts = await banks.FindAsync(x => x.ShopId == shop.Id, token);
                var decision = lease.CurrentDecision();
                if (ShopSetupAccess.Denial(decision, allowSetup: true) is { } denied)
                {
                    return denied;
                }

                var applied = await ApplyAtomicDeclarationAsync(shop, command, now, token);
                if (applied.IsError)
                {
                    return applied.Errors;
                }

                return ShopDetailsDto.From(
                    shop,
                    accounts.Count > 0 ? accounts[0] : null,
                    ShopSetupAccess.Hint(shop.Id, ShopRole.Owner, decision));
            },
            ct);
        if (!result.IsError)
        {
            await updates.NotifyShopUpdateAsync("ShopTaxProfileChanged", command.ShopId, [], now, CancellationToken.None);
        }

        return result;
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<Success>> ApplyAtomicDeclarationAsync(
        Shop shop,
        DeclareShopTaxProfileCommand command,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var previousRegime = shop.TaxRegime;
        var previousGstNumber = shop.GstNumber;
        var previousSeriesCode = shop.InvoiceSeriesCode;

        var declared = Declare(shop, command.Profile, command.GstNumber, command.UserId, now);
        if (declared.IsError)
        {
            return declared.Errors;
        }

        var regimeOrGstinChanged = previousRegime != shop.TaxRegime
            || !string.Equals(previousGstNumber, shop.GstNumber, StringComparison.Ordinal);

        if (regimeOrGstinChanged && previousRegime != TaxRegime.NotDeclared)
        {
            var activeLeases = await leases.GetActiveByShopAsync(shop.Id, now, ct);
            var earliest = OfflineCutoverPolicy.FindEarliestActivationForTransition(
                activeLeases,
                shop.TaxRegime,
                shop.GstNumber,
                now);
            if (earliest.HasValue)
            {
                return DomainErrors.TaxProfile.ActiveOfflineLeasesRemain(earliest.Value);
            }
        }

        var businessDay = businessClock.GetBusinessDay(now, shop.BusinessTimeZoneId);
        if (command.GstRegistrationDate.HasValue)
        {
            var dateResult = shop.DeclareGstRegistrationDate(command.GstRegistrationDate.Value, businessDay.Date);
            if (dateResult.IsError)
            {
                return dateResult.Errors;
            }
        }

        var needsSeriesClaim = shop.TaxRegime is TaxRegime.Regular or TaxRegime.Composition
            && (regimeOrGstinChanged
                || !string.Equals(previousSeriesCode, shop.InvoiceSeriesCode, StringComparison.Ordinal));
        if (needsSeriesClaim)
        {
            var fiscalYear = FiscalYear.ForBusinessDate(businessDay.Date);
            var series = new InvoiceSeriesKey(
                shop.Id,
                shop.SellerRegistrationKey,
                shop.InvoiceSeriesCode,
                fiscalYear,
                DocumentNature.Invoice);
            var claimed = await invoiceNumberAllocator.ClaimSeriesAsync(series, ct);
            if (claimed.IsError)
            {
                return claimed.Errors;
            }
        }

        return Result.Success;
    }

    internal static ErrorOr<Success> Declare(
        Shop shop,
        ShopTaxProfileInput profile,
        string? gstNumber,
        Guid actorUserId,
        DateTimeOffset now) =>
        shop.DeclareTaxProfile(
            profile.LegalName,
            profile.StateCode,
            profile.TaxRegime,
            gstNumber,
            profile.InvoiceSeriesCode,
            profile.EInvoiceStatus ?? EInvoiceStatus.NotAttested,
            actorUserId,
            now,
            profile.CreditNoteSeriesCode);
}
