using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Tills;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.Customers.DTOs;
using Intelibill.Application.Features.Payments.DTOs;
using Intelibill.Application.Features.Payments.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Customers.Commands.RecordCustomerPayment;

/// <summary>
/// Records money collected from a customer: one <c>PAYMENT_RECEIVED</c> ledger entry, the
/// <see cref="PaymentReceipt"/> that explains it and any invoice allocations, in one transaction
/// under the customer → invoice locks a sale return also takes.
/// </summary>
public sealed class RecordCustomerPaymentCommandHandler(
    IUserRepository userRepository,
    ICustomerRepository customerRepository,
    ICustomerLedgerEntryRepository customerLedgerEntryRepository,
    IPaymentReceiptRepository paymentReceiptRepository,
    IBankAccountRepository bankAccountRepository,
    IPaymentTransactionRunner transactionRunner,
    IPostingPeriodPolicy postingPeriodPolicy,
    IUnitOfWork unitOfWork,
    ITillPostingService tillPosting,
    IShopLicenceFence licenceFence,
    PaymentCompletionPolicy completionPolicy,
    PaymentReceiptPoster receiptPoster)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.DueSettlement)]
    public async Task<ErrorOr<CustomerLedgerEntryDto>> HandleAsync(
        RecordCustomerPaymentCommand command,
        CancellationToken cancellationToken)
    {
        var actor = await userRepository.GetByIdWithDetailsAsync(command.ActorUserId, cancellationToken);
        if (actor is null)
        {
            return Errors.Auth.UserNotFound;
        }

        var actorMembership = actor.ShopMemberships.FirstOrDefault(sm => sm.ShopId == command.ActiveShopId);
        if (actorMembership is null || !actorMembership.IsActive)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (actorMembership.Role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Customer.UserIsNotOwnerOrManager;
        }

        var customer = await customerRepository.GetByShopAndIdAsync(command.ActiveShopId, command.CustomerId, cancellationToken);
        if (customer is null)
        {
            return Errors.Customer.CustomerNotFound;
        }

        if (command.BankAccountId is { } bankAccountId)
        {
            var bankAccount = await bankAccountRepository.GetByIdAsync(bankAccountId, cancellationToken);
            if (bankAccount is null || bankAccount.ShopId != command.ActiveShopId)
            {
                return Errors.Payment.BankAccountNotFound;
            }
        }

        var allocations = command.Allocations ?? [];
        var operationKey = FinancialOperationHasher.NormalizeKey(command.OperationKey)
            ?? throw new InvalidOperationException("The validator requires an operation key.");

        return await transactionRunner.RunAsync(
            new FinancialOperationScope(command.ActiveShopId, FinancialOperationType.CustomerPayment, operationKey)
            { SuspensionAction = LicenceAction.DueSettlement },
            command.ActorUserId,
            command.CustomerId,
            ComputeRequestHash(command, allocations),
            ct => PostAsync(command, allocations, ct),
            cancellationToken);
    }
#pragma warning restore CA1062

    /// <summary>
    /// The payment's business fields and till context, never the actor: another owner or manager
    /// resending the same key reconciles the same payment.
    /// </summary>
    internal static string ComputeRequestHash(RecordCustomerPaymentCommand command, IReadOnlyList<PaymentAllocationRequest> allocations) =>
        FinancialOperationHasher.Compute(new CustomerPaymentPayload(
            command.CustomerId,
            FinancialOperationHasher.NormalizeAmount(command.Amount),
            command.PaymentDate,
            string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim(),
            command.Method,
            command.BankAccountId,
            string.IsNullOrWhiteSpace(command.ExternalReference) ? null : command.ExternalReference.Trim(),
            allocations
                .OrderBy(a => a.TargetId)
                .Select(a => a.ForHash(PaymentAllocationTargetType.CustomerInvoice))
                .ToList(),
            command.Till));

    private async Task<ErrorOr<CustomerLedgerEntryDto>> PostAsync(
        RecordCustomerPaymentCommand command,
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

        var locked = await LockCustomerAndTargetsAsync(command, allocationRequests, cancellationToken);
        if (locked.IsError)
        {
            return locked.Errors;
        }

        var prepared = await PrepareReceiptAsync(command, allocationRequests, licence.Value, cancellationToken);
        if (prepared.IsError)
        {
            return prepared.Errors;
        }

        var (paymentEntry, receipt, allocations) = prepared.Value;

        await StagePaymentAsync(paymentEntry, receipt, allocations, cancellationToken);

        if (acquired.Value is { } session)
        {
            var appended = await AppendTillMovementAsync(session, command, receipt, cancellationToken);
            if (appended.IsError)
            {
                return appended.Errors;
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var balance = await customerLedgerEntryRepository.GetCustomerBalanceAsync(
            command.ActiveShopId,
            command.CustomerId,
            cancellationToken);

        return new CustomerLedgerEntryDto(
            paymentEntry.Id,
            paymentEntry.SaleId,
            paymentEntry.EntryType,
            paymentEntry.Amount,
            paymentEntry.EntryDate,
            paymentEntry.Notes,
            balance,
            receipt.Id);
    }

    private async Task<ErrorOr<(
        CustomerLedgerEntry PaymentEntry,
        PaymentReceipt Receipt,
        IReadOnlyList<PaymentAllocation> Allocations)>> PrepareReceiptAsync(
        RecordCustomerPaymentCommand command,
        IReadOnlyList<PaymentAllocationRequest> allocationRequests,
        ShopLicenceLease licence,
        CancellationToken cancellationToken)
    {
        var paymentEntryResult = CustomerLedgerEntry.Create(
            command.ActiveShopId,
            command.CustomerId,
            saleId: null,
            CustomerLedgerEntryType.PaymentReceived,
            command.Amount,
            command.PaymentDate,
            command.Notes,
            command.ActorUserId);

        if (paymentEntryResult.IsError)
        {
            return paymentEntryResult.Errors;
        }

        var paymentEntry = paymentEntryResult.Value;
        var receiptResult = RecordReceipt(command, paymentEntry);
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

        return (paymentEntry, receipt, allocations.Value);
    }

    private async Task<ErrorOr<TillSession?>> AcquireTillSessionAsync(
        RecordCustomerPaymentCommand command,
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

    private async Task<ErrorOr<Success>> LockCustomerAndTargetsAsync(
        RecordCustomerPaymentCommand command,
        IReadOnlyList<PaymentAllocationRequest> allocationRequests,
        CancellationToken cancellationToken)
    {
        var lockOutcome = await paymentReceiptRepository.LockPartyAndTargetsAsync(
            command.ActiveShopId,
            PaymentPartyType.Customer,
            command.CustomerId,
            allocationRequests.Select(a => a.TargetId).ToList(),
            [],
            cancellationToken);
        switch (lockOutcome)
        {
            case RowLockOutcome.Acquired:
                return Result.Success;
            case RowLockOutcome.NotFound:
                return Errors.Customer.CustomerNotFound;
            case RowLockOutcome.TimedOut:
                return Errors.Payment.Busy;
            default:
                throw new InvalidOperationException($"Unknown payment lock outcome '{lockOutcome}'.");
        }
    }

    private ErrorOr<PaymentReceipt> RecordReceipt(RecordCustomerPaymentCommand command, CustomerLedgerEntry paymentEntry) =>
        receiptPoster.RecordReceipt(
            command.ActiveShopId,
            PaymentPartyType.Customer,
            command.CustomerId,
            command.Amount,
            command.Method,
            command.BankAccountId,
            command.ExternalReference,
            command.PaymentDate,
            command.Notes,
            paymentEntry.Id,
            expenseId: null,
            command.ActorUserId);

    private async Task StagePaymentAsync(
        CustomerLedgerEntry paymentEntry,
        PaymentReceipt receipt,
        IReadOnlyList<PaymentAllocation> allocations,
        CancellationToken cancellationToken)
    {
        await customerLedgerEntryRepository.AddAsync(paymentEntry, cancellationToken);
        await receiptPoster.StageReceiptAsync(receipt, allocations, cancellationToken);
    }

    private async Task<ErrorOr<Success>> AppendTillMovementAsync(
        TillSession session,
        RecordCustomerPaymentCommand command,
        PaymentReceipt receipt,
        CancellationToken cancellationToken) =>
        await receiptPoster.AppendTillMovementAsync(
            session,
            TillMovementSource.CustomerPayment,
            1m,
            receipt,
            command.OperationKey,
            command.Notes,
            command.ActorUserId,
            cancellationToken);

    private sealed record CustomerPaymentPayload(
        Guid CustomerId,
        decimal Amount,
        DateOnly PaymentDate,
        string? Notes,
        ReceiptTenderMethod? Method,
        Guid? BankAccountId,
        string? ExternalReference,
        IReadOnlyList<PaymentAllocationRequest> Allocations,
        TillPostingContext? Till);

}
