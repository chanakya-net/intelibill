using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Tills;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.Payments.DTOs;
using Intelibill.Application.Features.Payments.Services;
using Intelibill.Application.Features.SupplierLedger.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.SupplierLedger.Commands.MakeSupplierPayment;

/// <summary>
/// Records money paid to a supplier: one <c>PAYMENT_MADE</c> ledger entry, its linked expense, the
/// <see cref="PaymentReceipt"/> that explains both and any purchase-receipt allocations, in one
/// transaction under the supplier → purchase receipt locks.
/// </summary>
public sealed class MakeSupplierPaymentCommandHandler(
    SupplierPaymentSubjectReader subjectReader,
    IPaymentReceiptRepository paymentReceiptRepository,
    IPaymentTransactionRunner transactionRunner,
    IPostingPeriodPolicy postingPeriodPolicy,
    IUnitOfWork unitOfWork,
    ITillPostingService tillPosting,
    IShopLicenceFence licenceFence,
    PaymentCompletionPolicy completionPolicy,
    PaymentReceiptPoster receiptPoster,
    SupplierPaymentExpensePoster expensePoster)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.DueSettlement)]
    public async Task<ErrorOr<SupplierLedgerEntryDto>> HandleAsync(
        MakeSupplierPaymentCommand command,
        CancellationToken cancellationToken)
    {
        var subjects = await subjectReader.CheckAsync(command, cancellationToken);
        if (subjects.IsError)
        {
            return subjects.Errors;
        }

        var allocations = command.Allocations ?? [];
        var operationKey = FinancialOperationHasher.NormalizeKey(command.OperationKey)
            ?? throw new InvalidOperationException("The validator requires an operation key.");

        return await transactionRunner.RunAsync(
            new FinancialOperationScope(command.ActiveShopId, FinancialOperationType.SupplierPayment, operationKey)
            { SuspensionAction = LicenceAction.DueSettlement },
            command.ActorUserId,
            command.SupplierId,
            ComputeRequestHash(command, allocations),
            ct => PostAsync(command, allocations, ct),
            cancellationToken);
    }
#pragma warning restore CA1062

    /// <summary>
    /// The payment's business fields and till context, never the actor: another owner or manager
    /// resending the same key reconciles the same payment.
    /// </summary>
    internal static string ComputeRequestHash(MakeSupplierPaymentCommand command, IReadOnlyList<PaymentAllocationRequest> allocations) =>
        FinancialOperationHasher.Compute(new SupplierPaymentPayload(
            command.SupplierId,
            FinancialOperationHasher.NormalizeAmount(command.Amount),
            command.PaymentDate,
            string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim(),
            command.Method,
            command.BankAccountId,
            string.IsNullOrWhiteSpace(command.ExternalReference) ? null : command.ExternalReference.Trim(),
            allocations
                .OrderBy(a => a.TargetId)
                .Select(a => a.ForHash(PaymentAllocationTargetType.SupplierReceipt))
                .ToList(),
            command.Till));

    private async Task<ErrorOr<SupplierLedgerEntryDto>> PostAsync(
        MakeSupplierPaymentCommand command,
        IReadOnlyList<PaymentAllocationRequest> allocationRequests,
        CancellationToken cancellationToken)
    {
        var licence = await licenceFence.EnterAsync(command.ActiveShopId, LicenceAction.DueSettlement, cancellationToken);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (PaymentCompletionPolicy.Denial(licence.Value.CurrentDecision()) is { } denied)
        {
            return denied;
        }

        // The payment is dated by the caller; its month must be open, and stays so until this commits.
        var fence = await postingPeriodPolicy.AuthorizeForWriteAsync(command.ActiveShopId, command.PaymentDate, cancellationToken);
        if (fence.IsError)
        {
            return fence.Errors;
        }

        var acquired = await AcquireTillSessionAsync(command, cancellationToken);
        if (acquired.IsError)
        {
            return acquired.Errors;
        }

        var locked = await LockSupplierAndTargetsAsync(command, allocationRequests, cancellationToken);
        if (locked.IsError)
        {
            return locked.Errors;
        }

        var prepared = await PrepareReceiptAsync(command, allocationRequests, licence.Value, cancellationToken);
        if (prepared.IsError)
        {
            return prepared.Errors;
        }

        var (_, _, entry, _, receipt, _) = prepared.Value;

        await StagePaymentAsync(prepared.Value, cancellationToken);

        if (acquired.Value is { } session)
        {
            var appended = await AppendTillMovementAsync(session, command, receipt, cancellationToken);
            if (appended.IsError)
            {
                return appended.Errors;
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var e = entry;
        return new SupplierLedgerEntryDto(e.Id, e.SupplierId, e.EntryType, e.Amount, e.EntryDate, e.Notes, receipt.Id);
    }

    private sealed record SupplierPayment(
        ExpenseCategory Category,
        bool NewCategory,
        SupplierLedgerEntry Entry,
        Expense Expense,
        PaymentReceipt Receipt,
        IReadOnlyList<PaymentAllocation> Allocations);

    private async Task<ErrorOr<SupplierPayment>> PrepareReceiptAsync(
        MakeSupplierPaymentCommand command,
        IReadOnlyList<PaymentAllocationRequest> allocationRequests,
        ShopLicenceLease licence,
        CancellationToken cancellationToken)
    {
        var entryOrError = SupplierLedgerEntry.Create(
            command.ActiveShopId,
            command.SupplierId,
            batchId: null,
            SupplierLedgerEntryType.PaymentMade,
            amount: command.Amount,
            command.PaymentDate,
            command.Notes,
            command.ActorUserId);

        if (entryOrError.IsError)
        {
            return entryOrError.Errors;
        }

        var (category, newCategory) = await expensePoster.ResolveExpenseCategoryAsync(command.ActiveShopId, cancellationToken);

        var entry = entryOrError.Value;
        var expense = SupplierPaymentExpensePoster.CreateExpense(
            command.ActiveShopId,
            category.Id,
            command.Amount,
            command.Notes,
            command.PaymentDate,
            command.ActorUserId,
            entry.Id);

        var receiptResult = RecordReceipt(command, entry, expense);
        if (receiptResult.IsError)
        {
            return receiptResult.Errors;
        }

        var receipt = receiptResult.Value;
        var allocations = await receiptPoster.PlanAllocationsAsync(receipt, allocationRequests, command.ActorUserId, cancellationToken);
        if (allocations.IsError)
        {
            return allocations.Errors;
        }

        var permitted = await completionPolicy.CheckSettlementAsync(licence, receipt, allocationRequests, cancellationToken);
        if (permitted.IsError)
        {
            return permitted.Errors;
        }

        return new SupplierPayment(category, newCategory, entry, expense, receipt, allocations.Value);
    }

    private async Task<ErrorOr<TillSession?>> AcquireTillSessionAsync(
        MakeSupplierPaymentCommand command,
        CancellationToken cancellationToken)
    {
        var gate = await tillPosting.GateAsync(command.ActiveShopId, cancellationToken);
        if (gate.IsError)
        {
            return gate.Errors;
        }

        if (gate.Value && command.Method is (null or ReceiptTenderMethod.UnknownRecordedMethod))
        {
            return Errors.Till.TenderRequired;
        }

        return await tillPosting.AcquireAsync(
            command.ActiveShopId,
            command.ActorUserId,
            command.Till,
            command.PaymentDate,
            cancellationToken);
    }

    private async Task<ErrorOr<Success>> LockSupplierAndTargetsAsync(
        MakeSupplierPaymentCommand command,
        IReadOnlyList<PaymentAllocationRequest> allocationRequests,
        CancellationToken cancellationToken)
    {
        var lockOutcome = await paymentReceiptRepository.LockPartyAndTargetsAsync(
            command.ActiveShopId,
            PaymentPartyType.Supplier,
            command.SupplierId,
            allocationRequests.Where(a => a.TargetType != PaymentAllocationTargetType.SupplierBill).Select(a => a.TargetId).ToList(),
            PaymentAllocationTargets.BillIds(allocationRequests),
            cancellationToken);
        switch (lockOutcome)
        {
            case RowLockOutcome.Acquired:
                return Result.Success;
            case RowLockOutcome.NotFound:
                return Errors.Supplier.SupplierNotFound;
            case RowLockOutcome.TimedOut:
                return Errors.Payment.Busy;
            default:
                throw new InvalidOperationException($"Unknown payment lock outcome '{lockOutcome}'.");
        }
    }

    private ErrorOr<PaymentReceipt> RecordReceipt(
        MakeSupplierPaymentCommand command,
        SupplierLedgerEntry entry,
        Expense expense) =>
        receiptPoster.RecordReceipt(
            command.ActiveShopId,
            PaymentPartyType.Supplier,
            command.SupplierId,
            command.Amount,
            command.Method,
            command.BankAccountId,
            command.ExternalReference,
            command.PaymentDate,
            command.Notes,
            entry.Id,
            expense.Id,
            command.ActorUserId);

    private async Task StagePaymentAsync(SupplierPayment payment, CancellationToken cancellationToken)
    {
        var (category, newCategory, entry, expense, receipt, allocations) = payment;
        await expensePoster.StageAsync(category, newCategory, entry, expense, cancellationToken);
        await receiptPoster.StageReceiptAsync(receipt, allocations, cancellationToken);
    }

    private async Task<ErrorOr<Success>> AppendTillMovementAsync(
        TillSession session,
        MakeSupplierPaymentCommand command,
        PaymentReceipt receipt,
        CancellationToken cancellationToken) =>
        await receiptPoster.AppendTillMovementAsync(
            session,
            TillMovementSource.SupplierPayment,
            -1m,
            receipt,
            command.OperationKey,
            command.Notes,
            command.ActorUserId,
            cancellationToken);

    private sealed record SupplierPaymentPayload(
        Guid SupplierId,
        decimal Amount,
        DateOnly PaymentDate,
        string? Notes,
        ReceiptTenderMethod? Method,
        Guid? BankAccountId,
        string? ExternalReference,
        IReadOnlyList<PaymentAllocationRequest> Allocations,
        TillPostingContext? Till);

}
