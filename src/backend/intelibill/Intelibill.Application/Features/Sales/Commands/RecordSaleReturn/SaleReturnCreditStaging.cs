using ErrorOr;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.Sales.Services.CreditNotes;
using Intelibill.Application.Features.Sales.Services.Returns;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Commands.RecordSaleReturn;

/// <summary>
/// Stages customer return credits, store credit vouchers, the return accounting snapshot, optional
/// statutory GST credit note attachment, and repository additions without saving or committing.
/// </summary>
public sealed class SaleReturnCreditStaging(
    SaleReturnCreditIssuer creditIssuer,
    ISaleReturnRepository saleReturnRepository)
{
#pragma warning disable CA1062 // An explicit null guard on these inputs would change exception behavior.
    public async Task<ErrorOr<Success>> StageAsync(
        RecordSaleReturnCommand command,
        SaleReturnPrepared prepared,
        SaleReturn saleReturn,
        CreditNoteIssueContext? gstCreditNoteContext,
        GstReporting gstReporting,
        CancellationToken cancellationToken)
    {
        var validated = prepared.Validated;
        CustomerLedgerEntry? returnCredit = null;
        if (validated.Sale.CustomerId.HasValue && validated.Calculation.DueReductionAmount > 0m)
        {
            var returnCreditResult = SaleReturnCreditIssuer.CreateReturnCredit(
                command,
                validated,
                prepared.BusinessDay,
                prepared.ReturnNumber);
            if (returnCreditResult.IsError)
            {
                return returnCreditResult.Errors;
            }

            returnCredit = returnCreditResult.Value;
        }

        CreditNote? creditNote = null;
        if (command.PayoutDestination == ReturnPayoutDestination.CreditNote
            && validated.Calculation.PayoutAmount > 0m)
        {
            var creditNoteResult = await creditIssuer.IssueCreditNoteAsync(
                command,
                validated,
                saleReturn,
                prepared.BusinessDay,
                prepared.ReturnNumber,
                cancellationToken);
            if (creditNoteResult.IsError)
            {
                return creditNoteResult.Errors;
            }

            creditNote = creditNoteResult.Value;
        }

        var snapshot = ReturnAccountingSnapshot.Create(
            prepared.AccountingPolicyVersion,
            prepared.Classification,
            BuildSettlements(
                validated.Sale,
                validated.Calculation,
                command.PayoutDestination,
                returnCredit,
                creditNote));
        if (snapshot.IsError)
        {
            return snapshot.Errors;
        }

        var posting = saleReturn.PostAccounting(snapshot.Value);
        if (posting.IsError)
        {
            return posting.Errors;
        }

        if (gstCreditNoteContext is not null)
        {
            var attached = AttachGstCreditNote(gstCreditNoteContext, validated.Sale, saleReturn, gstReporting);
            if (attached.IsError)
            {
                return attached.Errors;
            }
        }

        await saleReturnRepository.AddAsync(saleReturn, cancellationToken);
        await creditIssuer.AddCreditsAsync(returnCredit, creditNote, cancellationToken);
        return Result.Success;
    }
#pragma warning restore CA1062

    private static ErrorOr<Success> AttachGstCreditNote(
        CreditNoteIssueContext context,
        Sale sale,
        SaleReturn saleReturn,
        GstReporting gstReporting)
    {
        var built = CreditNoteDocumentBuilder.Build(context, sale, saleReturn);
        if (built.IsError)
        {
            return built.Errors;
        }

        if (built.Value is null)
        {
            return Result.Success;
        }

        return saleReturn.AttachCreditNote(built.Value, gstReporting.For(built.Value.Buyer.IsRegistered));
    }

    /// <summary>
    /// The settlement legs exactly as the return moved money: the due reduction through the
    /// customer's ledger entry, the payout as the store credit voucher issued or as a refund outside the books.
    /// </summary>
    private static List<ReturnSettlementInput> BuildSettlements(
        Sale sale,
        SaleReturnCalculationResult calculation,
        ReturnPayoutDestination? payoutDestination,
        CustomerLedgerEntry? returnCredit,
        CreditNote? creditNote)
    {
        var settlements = new List<ReturnSettlementInput>(2);
        if (calculation.DueReductionAmount > 0m)
        {
            settlements.Add(new ReturnSettlementInput(
                ReturnSettlementKind.ReceivableReduction,
                calculation.DueReductionAmount,
                sale.CustomerId,
                CustomerLedgerEntryId: returnCredit?.Id));
        }

        if (calculation.PayoutAmount > 0m)
        {
            settlements.Add(payoutDestination == ReturnPayoutDestination.CreditNote && creditNote is not null
                ? new ReturnSettlementInput(
                    ReturnSettlementKind.StoreCreditIssued,
                    calculation.PayoutAmount,
                    sale.CustomerId,
                    creditNote.Id)
                : new ReturnSettlementInput(
                    ReturnSettlementKind.ExternalRefund,
                    calculation.PayoutAmount,
                    sale.CustomerId));
        }

        return settlements;
    }
}
