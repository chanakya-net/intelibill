using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Licensing.Offline;
using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using DomainErrors = Intelibill.Domain.Common.Errors;
using Errors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.Sales.Commands.ReserveInvoiceLease;

public sealed class ReserveInvoiceLeaseCommandHandler(
    IUserRepository userRepository,
    IShopRepository shopRepository,
    IMembershipAuthorityRepository membershipAuthority,
    IInvoiceLeaseRepository invoiceLeaseRepository,
    IInvoiceNumberAllocator invoiceNumberAllocator,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    IShopLicenceFence licenceFence,
    IOfflineLicencePermitIssuer permitIssuer,
    IGstFilingProfileReader gstFilingProfileReader)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<ErrorOr<InvoiceLeaseDto>> HandleAsync(ReserveInvoiceLeaseCommand command, CancellationToken cancellationToken)
    {
        var actor = await userRepository.GetByIdWithDetailsAsync(command.ActorUserId, cancellationToken);
        if (actor is null)
        {
            return Errors.Auth.UserNotFound;
        }

        var membership = actor.ShopMemberships.FirstOrDefault(sm => sm.ShopId == command.ShopId);
        if (membership is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (membership.Role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.InvoiceLease.UserNotAuthorized;
        }

        var blockSize = command.BlockSize ?? InvoiceLeaseDefaults.DefaultBlockSize;
        if (blockSize <= 0)
        {
            return Errors.InvoiceLease.BlockSizeInvalid;
        }

        if (blockSize > InvoiceLeaseDefaults.MaxBlockSize)
        {
            return Errors.InvoiceLease.BlockSizeTooLarge;
        }

        var reservation = await ReserveInTransactionAsync(command, blockSize, cancellationToken);
        if (reservation.IsError)
        {
            return reservation.Errors;
        }

        return ToDto(reservation.Value);
    }
#pragma warning restore CA1062

    private static LeaseTerms BuildLeaseTerms(Shop shop, InvoiceSellerProfile profile, int blockSize, DateTimeOffset reservedAt)
    {
        var fiscalYear = FiscalYear.ForDate(reservedAt);

        // A lease never straddles two fiscal years: its numbers carry this year's series, so it stops
        // when the next year starts (1 April 00:00 IST, the business-calendar boundary).
        var fullTerm = reservedAt.AddDays(InvoiceLeaseDefaults.LeaseDurationDays);
        var expiresAt = fullTerm < fiscalYear.NextStartsAt ? fullTerm : fiscalYear.NextStartsAt;

        var series = new InvoiceSeriesKey(
            shop.Id,
            shop.SellerRegistrationKey,
            profile.SeriesCode,
            fiscalYear,
            DocumentNature.Invoice);

        return new LeaseTerms(
            series,
            fiscalYear,
            blockSize,
            profile,
            reservedAt,
            expiresAt,
            shop.TaxProfileRevision,
            shop.GstConversionRevision);
    }

    private async Task<ErrorOr<LeaseReservation>> ReserveInTransactionAsync(
        ReserveInvoiceLeaseCommand command,
        int blockSize,
        CancellationToken cancellationToken)
    {
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        var committed = false;
        try
        {
            var staged = await StageLeaseAsync(command, blockSize, cancellationToken);
            if (staged.IsError)
            {
                return staged.Errors;
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitTransactionAsync(cancellationToken);
            committed = true;
            return staged.Value;
        }
        finally
        {
            if (!committed)
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }
        }
    }

    /// <summary>
    /// Runs inside the open transaction in strict lock order: trading fence -> actor row (shared) ->
    /// shop profile (shared) -> number range -> lease row and licence evidence.
    /// </summary>
    private async Task<ErrorOr<LeaseReservation>> StageLeaseAsync(
        ReserveInvoiceLeaseCommand command,
        int blockSize,
        CancellationToken cancellationToken)
    {
        if (await licenceFence.ReadTradingDenialAsync(command.ShopId, cancellationToken) is { } denied)
        {
            return denied;
        }

        var actorLock = await membershipAuthority.TryLockUserAsync(command.ActorUserId, forShare: true, cancellationToken);
        if (actorLock == RowLockOutcome.TimedOut)
        {
            return Errors.Licence.Busy;
        }

        if (actorLock == RowLockOutcome.NotFound)
        {
            return Errors.Auth.UserNotFound;
        }

        var shopLock = await membershipAuthority.TryLockShopAsync(command.ShopId, forShare: true, cancellationToken);
        if (shopLock == RowLockOutcome.TimedOut)
        {
            return Errors.Licence.Busy;
        }

        if (shopLock == RowLockOutcome.NotFound)
        {
            return Errors.Shop.ShopNotFound;
        }

        var shop = await shopRepository.GetCurrentForSetupAsync(command.ShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        if (shop.OfflineCutoverDrainStartedAt is not null)
        {
            return DomainErrors.TaxProfile.OfflineCutoverDraining;
        }

        // Read the clock once under the shop profile guard so profile, fiscal year and lease expiry agree.
        var reservedAt = OfflinePermitContractV1.Instant(timeProvider.GetUtcNow());
        var businessDate = BusinessCalendar.DateOf(reservedAt);
        var filingProfile = shop.TaxRegime == TaxRegime.Regular
            ? await gstFilingProfileReader.InForceOnAsync(shop.Id, businessDate, cancellationToken)
            : null;

        var profileOrError = InvoiceSellerProfileCapture.Capture(shop, filingProfile?.TurnoverBand);
        if (profileOrError.IsError)
        {
            return profileOrError.Errors;
        }

        var terms = BuildLeaseTerms(shop, profileOrError.Value, blockSize, reservedAt);

        return await LockRangeAndStageLeaseAsync(command, shop, terms, cancellationToken);
    }

    private async Task<ErrorOr<LeaseReservation>> LockRangeAndStageLeaseAsync(
        ReserveInvoiceLeaseCommand command,
        Shop shop,
        LeaseTerms terms,
        CancellationToken cancellationToken)
    {
        var range = await invoiceNumberAllocator.ReserveRangeAsync(terms.Series, terms.BlockSize, cancellationToken);
        if (range.IsError)
        {
            return range.Errors;
        }

        var lease = InvoiceLease.Create(
            shop.Id,
            range.Value.SequenceId,
            command.DeviceId,
            terms.FiscalYear.StartYear,
            range.Value.Prefix,
            range.Value.Start,
            range.Value.End,
            InvoiceNumberFormat.CounterPadding,
            terms.ReservedAt,
            terms.ExpiresAt,
            command.ActorUserId,
            command.SessionId,
            terms.Profile,
            terms.TaxProfileRevision,
            terms.GstConversionRevision);

        await invoiceLeaseRepository.AddAsync(lease, cancellationToken);

        var evidence = await CaptureLicenceEvidenceAsync(command, shop.Id, lease, terms.ReservedAt, cancellationToken);
        if (evidence.Refusal is { } refusal)
        {
            return refusal;
        }

        return new LeaseReservation(lease, terms.FiscalYear, evidence.Evidence);
    }

    private async Task<LicenceEvidenceOutcome> CaptureLicenceEvidenceAsync(
        ReserveInvoiceLeaseCommand command,
        Guid shopId,
        InvoiceLease lease,
        DateTimeOffset reservedAt,
        CancellationToken cancellationToken)
    {
        if (command.Session is null)
        {
            return new LicenceEvidenceOutcome(null, null);
        }

        var capture = await permitIssuer.CaptureGrantAsync(command.Session, lease, reservedAt, cancellationToken);
        if (capture.IsError)
        {
            var refusal = await ClassifyCaptureErrorAsync(shopId, capture.FirstError, cancellationToken);
            return new LicenceEvidenceOutcome(refusal, null);
        }

        var evidence = new InvoiceLeaseLicenceEvidenceDto(
            OfflinePermitContractV1.Version,
            capture.Value.GrantId,
            OfflinePermitContractV1.Digest(capture.Value.SignedGrant),
            capture.Value.KeyId);
        return new LicenceEvidenceOutcome(null, evidence);
    }

    private static InvoiceLeaseDto ToDto(LeaseReservation reservation)
    {
        var lease = reservation.Lease;
        return new InvoiceLeaseDto(
            lease.Id,
            lease.ShopId,
            lease.DeviceId,
            reservation.FiscalYear.Label,
            lease.Prefix,
            lease.NumberPadding,
            lease.RangeStart,
            lease.RangeEnd,
            lease.NextNumber,
            lease.RemainingCount,
            lease.ReservedAt,
            lease.ExpiresAt,
            lease.SellerProfile,
            reservation.Evidence,
            lease.TaxProfileRevision,
            lease.GstConversionRevision);
    }

    /// <summary>
    /// Applies the OfflinePermitIssuance legacy-fallback contract: null lets the unanchored lease commit with no
    /// licence evidence; a non-null error rolls the reservation back.
    /// </summary>
    private async Task<Error?> ClassifyCaptureErrorAsync(Guid shopId, Error error, CancellationToken cancellationToken)
    {
        if (error.Code == Errors.OfflinePermit.SigningUnavailable.Code ||
            error.Code == Errors.OfflinePermit.AuthorityUnavailable.Code)
        {
            return null;
        }

        if (error.Code.StartsWith("Licence.", StringComparison.Ordinal) &&
            error.Code != Errors.Licence.BusyCode)
        {
            return await licenceFence.ReadTradingDenialAsync(shopId, cancellationToken);
        }

        return error;
    }

    private sealed record LeaseTerms(
        InvoiceSeriesKey Series,
        FiscalYear FiscalYear,
        int BlockSize,
        InvoiceSellerProfile Profile,
        DateTimeOffset ReservedAt,
        DateTimeOffset ExpiresAt,
        int TaxProfileRevision,
        int? GstConversionRevision);

    private sealed record LeaseReservation(InvoiceLease Lease, FiscalYear FiscalYear, InvoiceLeaseLicenceEvidenceDto? Evidence);

    private sealed record LicenceEvidenceOutcome(Error? Refusal, InvoiceLeaseLicenceEvidenceDto? Evidence);
}
