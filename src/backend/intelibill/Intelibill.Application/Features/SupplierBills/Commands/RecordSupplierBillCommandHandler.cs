using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Payments.Services;
using Intelibill.Application.Features.SupplierBills.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using BillErrors = Intelibill.Domain.Common.Errors.SupplierBill;

namespace Intelibill.Application.Features.SupplierBills.Commands;

public sealed class RecordSupplierBillCommandHandler(
    IShopRepository shops,
    ILiveSessionAuthority sessions,
    IPaymentTransactionRunner transactions,
    IShopLicenceFence licence,
    IPostingPeriodPolicy periods,
    ISupplierBillLock locks,
    IBusinessClock clock,
    SupplierBillDraftLoader loader,
    SupplierBillPoster poster,
    IUnitOfWork unitOfWork)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<ErrorOr<SupplierBillResultDto>> HandleAsync(RecordSupplierBillCommand command, CancellationToken ct)
    {
        if (await VerifyAsync(command, ct) is { } denied)
        {
            return denied;
        }

        var key = FinancialOperationHasher.NormalizeKey(command.Request.OperationKey);
        if (key is null || key.Length > OperationReceipt.MaxKeyLength)
        {
            return Errors.Operation.InvalidKey;
        }

        var scope = new FinancialOperationScope(command.Shop, FinancialOperationType.SupplierBillRecord, key)
        {
            SuspensionAction = LicenceAction.NewTrading,
            RecheckReplayAuthority = token => VerifyAsync(command, token),
            RecheckBeforeCommit = token => VerifyAsync(command, token),
        };
        var hash = SupplierBillIntentHash.ForRecord(command.Request);
        return await transactions.RunAsync<SupplierBillResultDto>(
            scope, command.Actor, command.Request.SupplierId, hash, token => PostAsync(command, token), ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<SupplierBillResultDto>> PostAsync(RecordSupplierBillCommand command, CancellationToken ct)
    {
        var licenceLease = await licence.EnterAsync(command.Shop, LicenceAction.NewTrading, ct);
        if (licenceLease.IsError)
        {
            return licenceLease.Errors;
        }

        if (licenceLease.Value.CurrentDecision().EnforcedDenial() is { } admissionDenied)
        {
            return admissionDenied;
        }

        var shop = await shops.GetByIdAsync(command.Shop, ct);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var now = clock.UtcNow;
        var today = clock.GetBusinessDate(now, shop.BusinessTimeZoneId);
        var request = command.Request;
        var bookingDate = request.BookingDate ?? today;
        if (bookingDate > today || bookingDate.Year < 2 || request.SupplierDocumentDate > bookingDate)
        {
            return BillErrors.DocumentDateInvalid;
        }

        var inward = new InwardPostingRequest(bookingDate, RecipientGstins: shop.GstNumber is { } gstin ? [gstin] : []);
        var period = await periods.AuthorizeForInwardWriteAsync(shop.Id, inward, ct);
        if (period.IsError)
        {
            return period.Errors;
        }

        var locked = await LockSupplierBillsAndLotsAsync(shop.Id, request, ct);
        if (locked.IsError)
        {
            return locked.Errors;
        }

        var recording = await RecordBillAsync(command, shop, now, bookingDate, period.Value, ct);
        if (recording.IsError)
        {
            return recording.Errors;
        }

        var (booking, recorded) = recording.Value;

        if (await locks.LockDocumentAndCheckExpenseAsync(recorded, ct))
        {
            return Errors.SupplierBill.DuplicateDocument;
        }

        var staged = await poster.StageAsync(recorded, booking.Lots, ct);
        if (staged.IsError)
        {
            return staged.Errors;
        }

        if (licenceLease.Value.CurrentDecision().EnforcedDenial() is { } writeDenied)
        {
            return writeDenied;
        }

        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (unitOfWork.IsUniqueViolation(ex, Intelibill.Domain.Common.SupplierBillConstraints.DocumentUnique))
        {
            return Errors.SupplierBill.DuplicateDocument;
        }

        return new SupplierBillResultDto(recorded.Id);
    }

    private async Task<ErrorOr<(SupplierBillBooking Booking, SupplierBill Recorded)>> RecordBillAsync(
        RecordSupplierBillCommand command,
        Shop shop,
        DateTimeOffset now,
        DateOnly bookingDate,
        PostingPeriodLease period,
        CancellationToken ct)
    {
        var loaded = await loader.LoadAsync(shop, command.Request, bookingDate, ct);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var booking = loaded.Value;
        var month = period.Inward.For(booking.Draft.Input.RecipientGstin);
        if (month.IsError)
        {
            return month.Errors;
        }

        var recorded = SupplierBill.Record(
            booking.Supplier,
            booking.Draft.Input with { ReturnMonth = month.Value },
            booking.Draft.Lines,
            booking.Original,
            command.Actor,
            now);
        if (recorded.IsError)
        {
            return recorded.Errors;
        }

        return (booking, recorded.Value);
    }

    private async Task<Error?> VerifyAsync(RecordSupplierBillCommand command, CancellationToken ct) =>
        await sessions.SessionDenialAsync(command.Session, command.Actor, command.Shop, ct)
        ?? await shops.VerifyAsync(command.Actor, command.Shop, ct);

    private async Task<ErrorOr<Success>> LockSupplierBillsAndLotsAsync(Guid shopId, SupplierBillRequest request, CancellationToken ct)
    {
        if (await locks.LockSupplierAsync(shopId, request.SupplierId, ct) == RowLockOutcome.NotFound)
        {
            return Errors.Supplier.SupplierNotFound;
        }

        if (request.OriginalBillId is { } original)
        {
            await locks.LockBillsAsync(shopId, request.SupplierId, [original], ct);
        }

        await locks.LockLotsAsync(shopId, request.SupplierId, SupplierBillDraftLoader.ReceiptIds(request), ct);

        return Result.Success;
    }
}
