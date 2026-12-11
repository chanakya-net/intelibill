using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Application.Features.Sales.Commands.RecordSaleReturn;
using Intelibill.Application.Features.Sales.Commands.VoidSaleReturn;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Queries.GetSaleDetail;
using Intelibill.Application.Features.Sales.Queries.GetSaleReturnCreditNote;
using Intelibill.Application.Features.Sales.Queries.PreviewSaleReturn;
using Intelibill.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Api.Controllers;

public sealed partial class SalesController : AuthenticatedControllerBase
{
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{saleId:guid}/returns/preview")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> PreviewSaleReturn(
        Guid saleId,
        [FromBody] PreviewSaleReturnRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<SaleReturnPreviewDto>>(
            new PreviewSaleReturnQuery(
                UserId!.Value,
                ActiveShopId!.Value,
                saleId,
                request.DueReductionOverrideAmount,
                request.DueOverrideReason,
                request.Items.Select(i => new PreviewSaleReturnItemQuery(
                    i.SaleItemId,
                    i.Quantity,
                    i.LineType,
                    i.Condition,
                    i.ApprovedRefundAmount,
                    i.Notes)).ToList()),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{saleId:guid}/returns")]
    [SuspensionAtSource(CheckRecovery = true)]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> RecordSaleReturn(
        Guid saleId,
        [FromBody] RecordSaleReturnRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var commitResult = await Bus.InvokeAsync<ErrorOr<Success>>(
            new RecordSaleReturnCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                saleId,
                request.PayoutDestination,
                request.DueReductionOverrideAmount,
                request.DueOverrideReason,
                request.Notes,
                request.CreditNoteExpiresAt,
                request.CreditNoteReason,
                request.Items.Select(i => new RecordSaleReturnItemCommand(
                    i.SaleItemId,
                    i.Quantity,
                    i.LineType,
                    i.Condition,
                    i.ApprovedRefundAmount,
                    i.Notes)).ToList(), request.OperationKey, request.Till, request.RefundTender, request.RefundConfirmed),
            cancellationToken);

        if (commitResult.IsError)
        {
            return commitResult.ToActionResult(_ => NoContent());
        }

        var saleResult = await Bus.InvokeAsync<ErrorOr<SaleDto>>(
            new GetSaleDetailQuery(UserId!.Value, ActiveShopId!.Value, saleId),
            cancellationToken);

        return saleResult.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("returns/{saleReturnId:guid}/void")]
    [SuspensionAtSource(CheckRecovery = true)]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> VoidSaleReturn(
        Guid saleReturnId,
        [FromBody] VoidSaleReturnRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<Success>>(
            new VoidSaleReturnCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                saleReturnId,
                request.Reason, request.OperationKey, request.Till, request.SettlementEvidence),
            cancellationToken);

        return result.ToActionResult(_ => NoContent());
    }
#pragma warning restore CA1062

    [HttpGet("returns/{saleReturnId:guid}/credit-note")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetSaleReturnCreditNote(
        Guid saleReturnId,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<GstCreditNoteDocumentDto>>(
            new GetSaleReturnCreditNoteQuery(ActiveShopId!.Value, UserId!.Value, saleReturnId),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
}
