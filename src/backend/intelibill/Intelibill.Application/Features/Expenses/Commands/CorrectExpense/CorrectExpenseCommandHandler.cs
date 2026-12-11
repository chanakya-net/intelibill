using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Features.Payments.Services;
using Intelibill.Application.Features.Tills.Services;
using Intelibill.Domain.ValueObjects;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.Expenses.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Expenses.Commands.CorrectExpense;

public sealed class CorrectExpenseCommandHandler(
    IUserRepository userRepository,
    IExpenseCategoryRepository expenseCategoryRepository,
    IExpenseRepository expenseRepository,
    IPostingPeriodPolicy postingPeriodPolicy,
    IUnitOfWork unitOfWork,
    IPaymentTransactionRunner transactionRunner,
    TillSourceSettlementService settlement,
    IShopLicenceFence licenceFence,
    ExpenseGstStager gst,
    ISupplierGstDocumentGuard gstDocuments)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<ExpenseDto>> HandleAsync(
        CorrectExpenseCommand command,
        CancellationToken cancellationToken)
    {
        var actor = await userRepository.GetByIdWithDetailsAsync(command.UserId, cancellationToken);
        if (actor is null)
        {
            return Errors.Auth.UserNotFound;
        }

        var membership = actor.ShopMemberships.FirstOrDefault(sm => sm.ShopId == command.ShopId);
        if (membership is null || !membership.IsActive)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (membership.Role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Expense.Forbidden;
        }

        var original = await expenseRepository.GetByIdAsync(command.OriginalExpenseId, cancellationToken);
        if (original is null || original.ShopId != command.ShopId)
        {
            return Errors.Expense.NotFound;
        }

        if (!IsTreatmentValid(command.Treatment, original.Treatment))
        {
            return Errors.Expense.InvalidTreatment;
        }

        if (original.Treatment == ExpenseTreatment.SupplierSettlement || original.SupplierLedgerEntryId.HasValue)
        {
            return Errors.Expense.SupplierSettlementCorrectionRefused;
        }

        var key = FinancialOperationHasher.NormalizeKey(command.OperationKey);
        if (command.Gst is not null && key is null)
        {
            return Errors.Expense.GstOperationKeyRequired;
        }

        var scope = key is null ? null : new FinancialOperationScope(command.ShopId, FinancialOperationType.ExpenseCorrection, key)
        {
            SuspensionAction = LicenceAction.SourceCorrection,
        };
        return await transactionRunner.RunAsync(
            scope,
            command.UserId,
            command.OriginalExpenseId,
            key is null ? null : ComputeRequestHash(command),
            ct => CorrectAsync(command, original, ct),
            cancellationToken);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<ExpenseDto>> CorrectAsync(
        CorrectExpenseCommand command,
        Expense original,
        CancellationToken cancellationToken)
    {
        var restricted = await ExpenseLicenceGuard.EnterCorrectionAsync(licenceFence, command.ShopId, cancellationToken);
        if (restricted.IsError)
        {
            return restricted.Errors;
        }

        // The original is voided in its own month and the replacement lands in the new one: both
        // must be open, taken lowest month first.
        var physical = command.SettlementEvidence is { Disposition: not TillSettlementDisposition.NoPhysicalMovement };
        var postingDate = physical ? await settlement.TodayAsync(command.ShopId, cancellationToken) : command.ExpenseDate;
        var dates = new[] { original.ExpenseDate, command.ExpenseDate, postingDate }.Distinct().Order().ToArray();
        var originalGst = await gst.LoadReversalSourceAsync(original, command.OperationKey, cancellationToken);
        if (originalGst.IsError)
        {
            return originalGst.Errors;
        }

        var reporting = await AuthorizePeriodsAsync(command, dates, originalGst.Value, cancellationToken);
        if (reporting.IsError)
        {
            return reporting.Errors;
        }

        var tillEnabled = await settlement.IsEnabledAsync(command.ShopId, cancellationToken);
        if ((tillEnabled || command.SettlementEvidence is not null) && (command.Amount <= 0 || !TillMoney.IsValid(command.Amount)))
        {
            return Errors.Till.AmountInvalid;
        }

        var acquired = await settlement.AcquireAsync(
            (command.ShopId, command.UserId), command.Till, command.OperationKey, command.SettlementEvidence,
            (original.Amount - command.Amount, postingDate), cancellationToken);
        if (acquired.IsError)
        {
            return acquired.Errors;
        }

        var locked = await expenseRepository.LockForCorrectionAsync(command.ShopId, original.Id, cancellationToken);
        if (LockedCorrectionDenial(locked, original) is { } lockedDenial)
        {
            return lockedDenial;
        }

        if (CorrectionDenial(restricted.Value.CurrentDecision(), original, command) is { } denied)
        {
            return denied;
        }

        var prepared = await PrepareCorrectionAsync(command, original, reporting.Value, cancellationToken);
        if (prepared.IsError)
        {
            return prepared.Errors;
        }

        var correction = prepared.Value;
        if (correction.GstDetail is { } detail && await gstDocuments.LockAndCheckExpenseAsync(
                detail.ShopId, detail.SupplierGstin, detail.FiscalYearStart, detail.BillNumberKey, original.Id, cancellationToken))
        {
            return Errors.Expense.GstBillDuplicate;
        }

        var posted = await StageCorrectionAsync(
            command, original, (correction, originalGst.Value), acquired.Value, restricted.Value.CurrentDecision(), cancellationToken);
        if (posted.IsError)
        {
            return posted.Errors;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ExpenseDtoMapper.Map(correction.Expense, correction.CategoryName, correction.GstDetail);
    }

    private async Task<ErrorOr<InwardGstReporting>> AuthorizePeriodsAsync(
        CorrectExpenseCommand command, DateOnly[] dates, GstInwardLine? original, CancellationToken ct)
    {
        if (command.Gst is null && original is null)
        {
            var financial = await postingPeriodPolicy.AuthorizeForWriteAsync(command.ShopId, dates, ct);
            return financial.IsError ? financial.Errors : InwardGstReporting.Natural(command.ExpenseDate);
        }

        var reversal = original is null ? null : new InwardGstReversal(original.RecipientGstin, original.GetReturnMonth());
        var request = new InwardPostingRequest(command.ExpenseDate, dates, command.Gst is null ? [] : null, reversal);
        var gstLease = await postingPeriodPolicy.AuthorizeForInwardWriteAsync(command.ShopId, request, ct);
        return gstLease.IsError ? gstLease.Errors : gstLease.Value.Inward;
    }

    private static Error? LockedCorrectionDenial(RowLockOutcome outcome, Expense original) =>
        outcome switch
        {
            RowLockOutcome.TimedOut => Errors.Payment.Busy,
            RowLockOutcome.NotFound => Errors.Expense.NotFound,
            _ => original.IsVoided ? Errors.Expense.AlreadyVoided : null,
        };

    private static Error? CorrectionDenial(LicenceDecision decision, Expense original, CorrectExpenseCommand command)
    {
        if (decision is { Enforced: true, Outcome: LicenceOutcome.Blocked })
        {
            return decision.Denial ?? Errors.Licence.VerificationUnavailable;
        }

        return decision is { Enforced: true, Outcome: LicenceOutcome.RequiresProvenSource }
            ? ExpenseLicenceGuard.ProveSource(original, command.Amount, command.ExpenseDate, command.PaidTo, command.Description)
            : null;
    }

    private static Error? WriteDenial(
        LicenceDecision decision,
        Expense original,
        CorrectExpenseCommand command,
        GstInwardLine? gstSource,
        ExpenseGstDetail? replacement)
    {
        if (CorrectionDenial(decision, original, command) is { } denied)
        {
            return denied;
        }

        return decision is { Enforced: true, Outcome: LicenceOutcome.RequiresProvenSource }
            ? ExpenseLicenceGuard.ProveGstSource(gstSource, replacement)
            : null;
    }

    private async Task<ErrorOr<PreparedExpenseCorrection>> PrepareCorrectionAsync(
        CorrectExpenseCommand command,
        Expense original,
        InwardGstReporting reporting,
        CancellationToken ct)
    {
        var categoryName = command.CategoryName.Trim();
        var category = await expenseCategoryRepository.GetByNameAsync(command.ShopId, categoryName, ct);
        if (category is null)
        {
            category = ExpenseCategory.Create(command.ShopId, categoryName, DateTimeOffset.UtcNow);
            await expenseCategoryRepository.AddAsync(category, ct);
        }

        var corrected = Expense.CreateCorrection(
            command.ShopId,
            category.Id,
            command.Amount,
            command.PaidTo,
            command.Description,
            command.ExpenseDate,
            command.UserId,
            command.OriginalExpenseId,
            command.Treatment ?? original.Treatment,
            original.SupplierLedgerEntryId,
            command.SettlementEvidence);
        var detail = await gst.BuildAsync(corrected, command.Gst, reporting, ct);
        if (detail.IsError)
        {
            return detail.Errors;
        }

        return new PreparedExpenseCorrection(corrected, category.Name, detail.Value);
    }

    private async Task<ErrorOr<Success>> StageCorrectionAsync(
        CorrectExpenseCommand command,
        Expense original,
        (PreparedExpenseCorrection Correction, GstInwardLine? ReversalSource) replacement,
        TillSession? till,
        LicenceDecision decision,
        CancellationToken ct)
    {
        var (correction, reversalSource) = replacement;

        if (WriteDenial(decision, original, command, reversalSource, correction.GstDetail) is { } denied)
        {
            return denied;
        }

        await gst.StageReversalAsync(reversalSource, correction.Expense, ct);

        original.MarkVoided();
        expenseRepository.Update(original);
        await gst.StageAsync(correction.GstDetail, ct);

        var appended = await settlement.AppendAsync(
            till, (TillMovementSource.ExpenseCorrection, correction.Expense.Id), command.UserId,
            command.OperationKey, command.SettlementEvidence, ct);
        if (appended.IsError)
        {
            return appended.Errors;
        }

        await expenseRepository.AddAsync(correction.Expense, ct);
        return Result.Success;
    }

    private sealed record PreparedExpenseCorrection(Expense Expense, string CategoryName, ExpenseGstDetail? GstDetail);

    private static bool IsTreatmentValid(ExpenseTreatment? requested, ExpenseTreatment original) =>
        requested is null || (Enum.IsDefined(requested.Value)
            && (requested.Value == ExpenseTreatment.SupplierSettlement) == (original == ExpenseTreatment.SupplierSettlement));

    internal static string ComputeRequestHash(CorrectExpenseCommand command) =>
        ExpenseIntentHash.Compute(new
        {
            command.UserId,
            command.OriginalExpenseId,
            CategoryName = command.CategoryName.Trim(),
            Amount = FinancialOperationHasher.NormalizeAmount(command.Amount),
            PaidTo = command.PaidTo.Trim(),
            Description = string.IsNullOrWhiteSpace(command.Description) ? null : command.Description.Trim(),
            command.ExpenseDate,
            command.Treatment,
            command.Till,
            command.SettlementEvidence,
        }, command.Gst);
}
