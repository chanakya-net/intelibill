using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.Returns;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Commands.RecordSaleReturn;

public sealed record SaleReturnPrepared(
    SaleReturnValidationResult Validated,
    IReadOnlyList<ReturnLineAccounting> Classification,
    string AccountingPolicyVersion,
    BusinessDay BusinessDay,
    string ReturnNumber);

/// <summary>
/// Validates a return, checks warnings and refund tender evidence, classifies its accounting lines,
/// and computes the business day and internal return number without taking locks or saving.
/// </summary>
public sealed class SaleReturnPreparation(
    ISaleRepository sales,
    ISaleReturnValidator saleReturnValidator,
    IReturnAccountingPolicy returnAccountingPolicy,
    ISaleReturnNumberGenerator saleReturnNumberGenerator,
    IBusinessClock businessClock)
{
#pragma warning disable CA1062 // An explicit null guard on command would change exception behavior.
    public async Task<ErrorOr<SaleReturnLockTarget>> ResolveSaleTargetAsync(
        RecordSaleReturnCommand command,
        bool ownsTransaction,
        CancellationToken cancellationToken)
    {
        if (ownsTransaction || await sales.ExistsAsync(command.ShopId, command.SaleId, cancellationToken))
        {
            return new SaleReturnLockTarget(command.SaleId, []);
        }

        return Errors.Sale.NotFound(command.SaleId);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on command would change exception behavior.
    public async Task<ErrorOr<SaleReturnPrepared>> PrepareAsync(
        RecordSaleReturnCommand command,
        DateTimeOffset processedAt,
        ShopLicenceLease licence,
        TillSession? session,
        CancellationToken cancellationToken)
    {
        var validation = await saleReturnValidator.ValidateAsync(
            BuildValidationRequest(command, processedAt, licence),
            cancellationToken);
        if (validation.IsError)
        {
            return validation.Errors;
        }

        var validated = validation.Value;
        if (validated.Membership.Role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Sale.ReturnForbidden;
        }

        var warningValidation = ValidateWarnings(validated.Calculation.Warnings);
        if (warningValidation.IsError)
        {
            return warningValidation.Errors;
        }

        if (session is not null)
        {
            var refundValidation = ValidateRefundTender(command, validated.Calculation);
            if (refundValidation.IsError)
            {
                return refundValidation.Errors;
            }
        }

        // Classified before anything moves: a refund the policy cannot classify is refused whole.
        var classification = returnAccountingPolicy.Classify(validated.Calculation.Lines
            .Select(line => new ReturnAccountingLineRequest(
                line.SaleItemId,
                line.MaxRefundAmount,
                line.TaxAmount,
                line.ApprovedRefundAmount))
            .ToList());
        if (classification.IsError)
        {
            return classification.Errors;
        }

        var businessDay = businessClock.GetBusinessDay(processedAt, validated.Shop.BusinessTimeZoneId);
        var returnNumber = saleReturnNumberGenerator.Generate(businessDay.Date);

        return new SaleReturnPrepared(
            validated,
            classification.Value,
            returnAccountingPolicy.Version,
            businessDay,
            returnNumber);
    }
#pragma warning restore CA1062

    private static SaleReturnValidationRequest BuildValidationRequest(
        RecordSaleReturnCommand command,
        DateTimeOffset processedAt,
        ShopLicenceLease licence) =>
        new(
            command.ActorUserId,
            command.ShopId,
            command.SaleId,
            command.DueReductionOverrideAmount,
            command.DueOverrideReason,
            command.Items.Select(item => new SaleReturnValidationLineRequest(
                item.SaleItemId,
                item.Quantity,
                item.LineType,
                item.Condition,
                item.ApprovedRefundAmount,
                item.Notes)).ToList(),
            processedAt,
            licence);

    private static ErrorOr<Success> ValidateRefundTender(
        RecordSaleReturnCommand command,
        SaleReturnCalculationResult calculation)
    {
        var external = command.PayoutDestination == ReturnPayoutDestination.Refund ? calculation.PayoutAmount : 0m;
        if (external > 0 && command.RefundTender is null)
        {
            return Errors.Till.TenderRequired;
        }

        if ((command.RefundConfirmed == true) != (external > 0))
        {
            return Errors.Till.RefundConfirmationInvalid;
        }

        var tenderValidation = TenderLine.ValidateLines(
            command.RefundTender is null ? [] : [command.RefundTender],
            external);
        return tenderValidation.IsError ? tenderValidation.Errors : Result.Success;
    }

    private static ErrorOr<Success> ValidateWarnings(
        IReadOnlyList<SaleReturnCalculationWarning> warnings)
    {
        var errors = warnings
            .Where(warning =>
                warning.Code == "sale_return.note_required.due_override"
                || warning.Code == "sale_return.due_override_exceeds_outstanding"
                || warning.Code == "sale_return.note_required.refund_override")
            .Select(warning => warning.Code switch
            {
                "sale_return.note_required.due_override" => Errors.Sale.ReturnDueOverrideReasonRequired,
                "sale_return.due_override_exceeds_outstanding" => Errors.Sale.ReturnDueReductionExceedsOutstandingDue,
                "sale_return.note_required.refund_override" => Errors.Sale.ReturnRefundOverrideReasonRequired,
                _ => Errors.Sale.ReturnDueOverrideReasonRequired,
            })
            .ToList();

        return errors.Count > 0 ? errors : Result.Success;
    }
}
