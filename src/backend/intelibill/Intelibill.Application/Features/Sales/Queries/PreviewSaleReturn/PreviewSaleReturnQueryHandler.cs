using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Payments.Services;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Services.Returns;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Sales.Queries.PreviewSaleReturn;

public sealed class PreviewSaleReturnQueryHandler(
    ISaleReturnValidator saleReturnValidator,
    IReturnAccountingPolicy returnAccountingPolicy,
    IShopRepository shops,
    IPaymentTransactionRunner transactions,
    IShopLicenceFence fence,
    IBusinessClock clock)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<SaleReturnPreviewDto>> Handle(
        PreviewSaleReturnQuery query,
        CancellationToken cancellationToken)
    {
        var member = await shops.GetMembershipAsync(query.ActorUserId, query.ShopId, cancellationToken);
        if (member is null || !member.IsActive)
        {
            return Errors.Shop.MembershipNotFound;
        }

        return await transactions.RunAsync<SaleReturnPreviewDto>(null, query.ActorUserId, query.SaleId, null,
            ct => PreviewAsync(query, ct), cancellationToken);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<SaleReturnPreviewDto>> PreviewAsync(PreviewSaleReturnQuery query, CancellationToken cancellationToken)
    {
        var licence = await fence.EnterAsync(query.ShopId, LicenceAction.SourceCorrection, cancellationToken);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (SaleReturnSourcePolicy.Denial(licence.Value.CurrentDecision()) is { } denied)
        {
            return denied;
        }

        var validation = await saleReturnValidator.ValidateAsync(
            new SaleReturnValidationRequest(
                query.ActorUserId,
                query.ShopId,
                query.SaleId,
                query.DueReductionOverrideAmount,
                query.DueOverrideReason,
                query.Items.Select(i => new SaleReturnValidationLineRequest(
                    i.SaleItemId,
                    i.Quantity,
                    i.LineType,
                    i.Condition,
                    i.ApprovedRefundAmount,
                    i.Notes)).ToList(), Licence: licence.Value),
            cancellationToken);

        if (validation.IsError)
        {
            return validation.Errors;
        }

        var role = await shops.GetActiveRoleAsync(query.ActorUserId, query.ShopId, cancellationToken);
        if (role is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        var validated = validation.Value;
        if (SaleReturnSourcePolicy.Check(licence.Value, validated.Sale, clock) is { } sourceDenied)
        {
            return sourceDenied;
        }

        return BuildPreview(validated, role is ShopRole.Owner or ShopRole.Manager);
    }

    private SaleReturnPreviewDto BuildPreview(SaleReturnValidationResult validated, bool hasFinancialAccess)
    {
        var calculationsBySaleItemId = validated.Calculation.Lines.ToDictionary(line => line.SaleItemId);

        return new SaleReturnPreviewDto(
            validated.Sale.Id,
            hasFinancialAccess,
            validated.Lines.Select(line =>
            {
                var calculated = calculationsBySaleItemId[line.Request.SaleItemId];
                return new SaleReturnPreviewLineDto(
                    line.Request.SaleItemId,
                    line.SaleItem.ItemId,
                    line.SaleItem.InventoryBatchId,
                    line.Request.Quantity,
                    line.ReturnedQuantity,
                    line.ReturnableQuantity,
                    line.Request.Condition,
                    line.Request.Condition == SaleReturnCondition.Restockable,
                    hasFinancialAccess ? new SaleReturnPreviewLineFinancialDto(
                        calculated.OriginalCostPrice,
                        calculated.OriginalSalesPrice,
                        calculated.OriginalTaxRatePercent,
                        calculated.OriginalIsPriceIncludingTax,
                        calculated.MaxRefundAmount,
                        calculated.ApprovedRefundAmount,
                        calculated.TaxableAmount,
                        calculated.TaxAmount) : null,
                        line.Disposition?.PhysicalQuantity ?? 0,
                        line.Disposition?.QuarantinedQuantity ?? 0,
                        line.Disposition?.ReasonCode);
            }).ToList(),
            hasFinancialAccess ? new SaleReturnPreviewFinancialDto(
                validated.Calculation.TotalRefundAmount,
                validated.Calculation.DueReductionAmount,
                validated.Calculation.PayoutAmount,
                validated.Calculation.TotalTaxableAmount,
                validated.Calculation.TotalTaxAmount,
                validated.Calculation.CustomerBalanceBefore,
                validated.Calculation.CustomerBalanceAfter) : null,
            FilterWarnings(WithAccountingWarning(validated.Calculation), hasFinancialAccess));
    }

    /// <summary>Posting refuses a refund the accounting policy cannot classify; the preview says so first.</summary>
    private IReadOnlyList<SaleReturnCalculationWarning> WithAccountingWarning(SaleReturnCalculationResult calculation)
    {
        var classification = returnAccountingPolicy.Classify(calculation.Lines
            .Select(line => new ReturnAccountingLineRequest(
                line.SaleItemId,
                line.MaxRefundAmount,
                line.TaxAmount,
                line.ApprovedRefundAmount))
            .ToList());

        if (!classification.IsError)
        {
            return calculation.Warnings;
        }

        return
        [
            .. calculation.Warnings,
            new SaleReturnCalculationWarning(
                "sale_return.accounting_unsupported",
                classification.FirstError.Description,
                SaleReturnWarningSeverity.Warning),
        ];
    }

    private static List<SaleReturnPreviewWarningDto> FilterWarnings(
        IReadOnlyList<SaleReturnCalculationWarning> warnings,
        bool hasFinancialAccess)
    {
        var visibleWarnings = hasFinancialAccess
            ? warnings
            : warnings.Where(w => w.Code == "sale_return.note_required.wastage");

        return visibleWarnings
            .Select(w => new SaleReturnPreviewWarningDto(w.Code, w.Message, w.Severity.ToString()))
            .ToList();
    }

}
