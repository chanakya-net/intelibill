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

namespace Intelibill.Application.Features.Expenses.Commands.RecordExpense;

public sealed class RecordExpenseCommandHandler(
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
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<ErrorOr<ExpenseDto>> HandleAsync(
        RecordExpenseCommand command,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(command.Treatment) || command.Treatment == ExpenseTreatment.SupplierSettlement)
        {
            return Errors.Expense.InvalidTreatment;
        }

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

        var key = FinancialOperationHasher.NormalizeKey(command.OperationKey);
        if (command.Gst is not null && key is null)
        {
            return Errors.Expense.GstOperationKeyRequired;
        }

        var scope = key is null ? null : new FinancialOperationScope(command.ShopId, FinancialOperationType.ExpenseRecord, key)
        {
            SuspensionAction = LicenceAction.NewTrading,
        };
        return await transactionRunner.RunAsync(
            scope,
            command.UserId,
            command.ShopId,
            key is null ? null : ComputeRequestHash(command),
            ct => PostAsync(command, ct),
            cancellationToken);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<ExpenseDto>> PostAsync(RecordExpenseCommand command, CancellationToken cancellationToken)
    {
        var licence = await licenceFence.EnterAsync(command.ShopId, LicenceAction.NewTrading, cancellationToken);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (ExpenseLicenceGuard.TradingDenial(licence.Value) is { } denied)
        {
            return denied;
        }

        var fence = command.Gst is null
            ? await postingPeriodPolicy.AuthorizeForWriteAsync(command.ShopId, command.ExpenseDate, cancellationToken)
            : await postingPeriodPolicy.AuthorizeForInwardWriteAsync(
                command.ShopId, new InwardPostingRequest(command.ExpenseDate), cancellationToken);
        if (fence.IsError)
        {
            return fence.Errors;
        }

        var payment = await CheckSettlementEvidenceAsync(command, cancellationToken);
        if (payment.IsError)
        {
            return payment.Errors;
        }

        var evidence = payment.Value;
        var acquired = await settlement.AcquireAsync(
            (command.ShopId, command.UserId), command.Till, command.OperationKey, evidence,
            (-command.Amount, command.ExpenseDate), cancellationToken);
        if (acquired.IsError)
        {
            return acquired.Errors;
        }

        if (ExpenseLicenceGuard.TradingDenial(licence.Value) is { } currentDenial)
        {
            return currentDenial;
        }

        var created = await BuildExpenseAsync(command, fence.Value, evidence, cancellationToken);
        if (created.IsError)
        {
            return created.Errors;
        }

        var (category, expense, gstDetail) = created.Value;

        if (gstDetail is { } detail && await gstDocuments.LockAndCheckExpenseAsync(
                detail.ShopId, detail.SupplierGstin, detail.FiscalYearStart, detail.BillNumberKey, null, cancellationToken))
        {
            return Errors.Expense.GstBillDuplicate;
        }

        await gst.StageAsync(gstDetail, cancellationToken);
        var appended = await settlement.AppendAsync(
            acquired.Value, (TillMovementSource.Expense, expense.Id), command.UserId, command.OperationKey, evidence, cancellationToken);
        if (appended.IsError)
        {
            return appended.Errors;
        }

        await expenseRepository.AddAsync(expense, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ExpenseDtoMapper.Map(expense, category.Name, gstDetail);
    }

    private async Task<ErrorOr<(ExpenseCategory Category, Expense Expense, ExpenseGstDetail? GstDetail)>> BuildExpenseAsync(
        RecordExpenseCommand command,
        PostingPeriodLease fence,
        TillSettlementEvidence? evidence,
        CancellationToken cancellationToken)
    {
        var category = await UpsertCategoryAsync(command.ShopId, command.CategoryName.Trim(), cancellationToken);

        var expense = Expense.Create(
            command.ShopId,
            category.Id,
            command.Amount,
            command.PaidTo,
            command.Description,
            command.ExpenseDate,
            command.UserId,
            command.Treatment,
            evidence);
        ErrorOr<ExpenseGstDetail?> gstDetail = command.Gst is null
            ? (ExpenseGstDetail?)null
            : await gst.BuildAsync(expense, command.Gst, fence.Inward, cancellationToken);
        if (gstDetail.IsError)
        {
            return gstDetail.Errors;
        }

        return (category, expense, gstDetail.Value);
    }

    private async Task<ExpenseCategory> UpsertCategoryAsync(Guid shopId, string categoryName, CancellationToken ct)
    {
        var category = await expenseCategoryRepository.GetByNameAsync(shopId, categoryName, ct);
        if (category is not null)
        {
            return category;
        }

        category = ExpenseCategory.Create(shopId, categoryName, DateTimeOffset.UtcNow);
        await expenseCategoryRepository.AddAsync(category, ct);
        return category;
    }

    internal static string ComputeRequestHash(RecordExpenseCommand command) =>
        ExpenseIntentHash.Compute(new
        {
            command.UserId,
            CategoryName = command.CategoryName.Trim(),
            Amount = FinancialOperationHasher.NormalizeAmount(command.Amount),
            PaidTo = command.PaidTo.Trim(),
            Description = string.IsNullOrWhiteSpace(command.Description) ? null : command.Description.Trim(),
            command.ExpenseDate,
            command.Treatment,
            command.Till,
            command.TenderLine,
            command.SettlementEvidence,
        }, command.Gst);

    private async Task<ErrorOr<TillSettlementEvidence?>> CheckSettlementEvidenceAsync(
        RecordExpenseCommand command,
        CancellationToken cancellationToken)
    {
        if (command.TenderLine is not null && command.SettlementEvidence is not null)
        {
            return Errors.Till.SettlementEvidenceInvalid;
        }

        var evidence = command.SettlementEvidence ?? (command.TenderLine is null
            ? null
            : new TillSettlementEvidence(TillSettlementDisposition.MoneyPaid, command.TenderLine, "Expense payment"));
        var tillEnabled = await settlement.IsEnabledAsync(command.ShopId, cancellationToken);
        if ((tillEnabled || evidence is not null) && (command.Amount <= 0 || !TillMoney.IsValid(command.Amount)))
        {
            return Errors.Till.AmountInvalid;
        }

        return evidence;
    }
}
