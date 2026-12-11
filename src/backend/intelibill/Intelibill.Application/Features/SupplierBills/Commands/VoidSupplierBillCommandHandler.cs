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

public sealed class VoidSupplierBillCommandHandler(
    IShopRepository shops,
    ILiveSessionAuthority sessions,
    IPaymentTransactionRunner transactions,
    IShopLicenceFence licence,
    IPostingPeriodPolicy periods,
    ISupplierBillLock locks,
    IBusinessClock clock,
    ISupplierBillRepository bills,
    SupplierBillPoster poster,
    IUnitOfWork unitOfWork)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<SupplierBillResultDto>> HandleAsync(VoidSupplierBillCommand command, CancellationToken ct)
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

        var scope = new FinancialOperationScope(command.Shop, FinancialOperationType.SupplierBillVoid, key)
        {
            SuspensionAction = LicenceAction.SourceCorrection,
            RecheckReplayAuthority = token => VerifyAsync(command, token),
            RecheckBeforeCommit = token => VerifyAsync(command, token),
        };
        var hash = FinancialOperationHasher.Compute(new { command.Id, Reason = command.Request.Reason.Trim() });
        return await transactions.RunAsync<SupplierBillResultDto>(
            scope, command.Actor, command.Id, hash, token => PostAsync(command, token), ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<SupplierBillResultDto>> PostAsync(VoidSupplierBillCommand command, CancellationToken ct)
    {
        var licenceLease = await licence.EnterAsync(command.Shop, LicenceAction.SourceCorrection, ct);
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

        var voidSource = await bills.GetVoidSourceAsync(shop.Id, command.Id, ct);
        if (voidSource is null)
        {
            return Errors.SupplierBill.NotFound;
        }

        var now = clock.UtcNow;
        var date = clock.GetBusinessDate(now, shop.BusinessTimeZoneId);
        var inward = new InwardPostingRequest(date, RecipientGstins: voidSource.RecipientGstin is { } gstin ? [gstin] : []);
        var period = await periods.AuthorizeForInwardWriteAsync(shop.Id, inward, ct);
        if (period.IsError)
        {
            return period.Errors;
        }

        var locked = await LockSupplierAndBillAsync(shop.Id, voidSource.SupplierId, command.Id, ct);
        if (locked.IsError)
        {
            return locked.Errors;
        }

        var loaded = await LoadVoidableBillAsync(command, licenceLease.Value, shop, ct);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var bill = loaded.Value;

        var lotIds = await bills.GetLinkedLotIdsAsync(shop.Id, bill.Id, ct);
        await locks.LockLotsAsync(shop.Id, voidSource.SupplierId, lotIds, ct);
        var lots = await bills.GetLinkedLotsAsync(shop.Id, bill.Id, ct);
        var voided = bill.Void(command.Request.Reason, command.Actor, now);
        if (voided.IsError)
        {
            return voided.Errors;
        }

        var month = period.Value.Inward.For(bill.RecipientGstin);
        if (month.IsError)
        {
            return month.Errors;
        }

        var staged = await poster.StageReversalAsync(bill, lots, (date, month.Value), command.Actor, now, ct);
        if (staged.IsError)
        {
            return staged.Errors;
        }

        await unitOfWork.SaveChangesAsync(ct);
        return new SupplierBillResultDto(bill.Id);
    }

    private async Task<ErrorOr<Success>> LockSupplierAndBillAsync(Guid shopId, Guid supplierId, Guid billId, CancellationToken ct)
    {
        if (await locks.LockSupplierAsync(shopId, supplierId, ct) == RowLockOutcome.NotFound)
        {
            return Errors.SupplierBill.NotFound;
        }

        await locks.LockBillsAsync(shopId, supplierId, [billId], ct);

        return Result.Success;
    }

    private async Task<ErrorOr<SupplierBill>> LoadVoidableBillAsync(
        VoidSupplierBillCommand command,
        ShopLicenceLease licenceLease,
        Shop shop,
        CancellationToken ct)
    {
        var bill = await bills.GetForVoidAsync(shop.Id, command.Id, ct);
        if (bill is null)
        {
            return Errors.SupplierBill.NotFound;
        }

        if (licenceLease.CurrentDecision().ExistingSourceDenial(bill.CreatedAt) is { } sourceDenied)
        {
            return sourceDenied;
        }

        if (bill.Status == SupplierBillStatus.Voided)
        {
            return BillErrors.AlreadyVoided;
        }

        if (bill.Source == SupplierBillSource.SupplierReturnCredit)
        {
            return Errors.SupplierBill.ReturnCreditCannotVoid;
        }

        if (await bills.HasRecordedNotesAsync(shop.Id, bill.Id, ct))
        {
            return Errors.SupplierBill.HasLinkedNotes;
        }

        if (await bills.HasActiveAllocationsAsync(shop.Id, bill.Id, ct))
        {
            return Errors.SupplierBill.HasAllocations;
        }

        return bill;
    }

    private async Task<Error?> VerifyAsync(VoidSupplierBillCommand command, CancellationToken ct) =>
        await sessions.SessionDenialAsync(command.Session, command.Actor, command.Shop, ct)
        ?? await shops.VerifyOwnerAsync(command.Actor, command.Shop, ct);
}
