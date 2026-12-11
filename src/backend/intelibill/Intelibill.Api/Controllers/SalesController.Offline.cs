using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Sales.Commands.ReserveInvoiceLease;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Queries.PreviewSale;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Api.Controllers;

public sealed partial class SalesController : AuthenticatedControllerBase
{
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("invoice-leases/reserve")]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.NewTrading)]
    public async Task<IActionResult> ReserveInvoiceLease(
        [FromBody] ReserveInvoiceLeaseRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var session = SessionClaims.TryRead(User);
        if (session is null)
        {
            return Unauthorized();
        }

        var result = await Bus.InvokeAsync<ErrorOr<InvoiceLeaseDto>>(
            new ReserveInvoiceLeaseCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                request.DeviceId,
                request.BlockSize,
                SessionId,
                session),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

    [HttpPost("offline-sync")]
    [Authorize(Policy = "OwnerManagerOrStaff")]
    [LicenceAction(LicenceAction.Recovery)]
    public async Task<IActionResult> SyncOfflineSales(
        [FromBody] OfflineSalesSyncRequest? request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        if (request?.Sales is null)
        {
            return new List<Error> { Errors.Sale.OfflineSalesRequired }.ToProblemResult();
        }

        var result = await Bus.InvokeAsync<ErrorOr<OfflineSalesSyncResponseDto>>(
            new SyncOfflineSalesCommand(
                UserId!.Value,
                ActiveShopId!.Value,
                request.DeviceId,
                request.Sales.Select(ToOfflineCommand).ToList()),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    private static OfflineSaleSyncCommand ToOfflineCommand(OfflineSaleSyncRequest s) =>
        new OfflineSaleSyncCommand(
            s.ClientSaleId,
            s.InvoiceNumber,
            s.SoldAt,
            s.CustomerId,
            s.CustomerName,
            s.CustomerPhone,
            s.PaymentMethod,
            s.PaidAmount,
            s.DueAmount,
            s.SubtotalBeforeDiscount,
            s.TotalBeforeDiscount,
            s.TotalDiscountAmount,
            s.TotalTaxAmount,
            s.TotalAmount,
            s.SaleDiscountOverrideType,
            s.SaleDiscountOverrideValue,
            s.ConfiguredSaleRuleId,
            s.ConfiguredSaleRuleType,
            s.ConfiguredSaleRulePercentage,
            s.ConfiguredSaleRuleThresholdAmount,
            s.Items.Select(i => new OfflineSaleSyncLineCommand(
                i.Barcode,
                i.BatchNumber,
                i.ItemName,
                i.Quantity,
                i.CostPrice,
                i.SalesPrice,
                i.Mrp,
                i.TaxRatePercent,
                i.IsPriceIncludingTax,
                i.InventoryBatchId,
                i.PreTaxAmountBeforeDiscount,
                i.ItemDiscountAmount,
                i.SaleDiscountAmount,
                i.TaxableAmount,
                i.TaxAmount,
                i.TotalAmount,
                i.ConfiguredBatchRuleId,
                i.ConfiguredBatchRulePercentage,
                i.ItemDiscountOverrideType,
                i.ItemDiscountOverrideValue,
                i.HsnCode,
                LineType: i.LineType ?? nameof(SaleLineType.Goods),
                ServiceId: i.ServiceId,
                ExpiryEvidence: i.ExpiryEvidence is null ? null : new OfflineExpiryLineEvidence(
                    i.ExpiryEvidence.EvidenceId,
                    i.ExpiryEvidence.CatalogVersion,
                    i.ExpiryEvidence.PolicyVersion,
                    i.ExpiryEvidence.BusinessDate,
                    i.ExpiryEvidence.ExpiryDate,
                    i.ExpiryEvidence.DecisionCode!)).NormalizeForSubmission(s.FrozenReceipt)).ToList(),
            s.CalculationVersion,
            s.IssuedByUserId,
            s.Till,
            s.TenderLines,
            s.TillBusinessDate,
            s.TillCashierId,
            s.LicenceEvidence,
            s.FrozenReceipt);

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("preview")]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> PreviewSale([FromBody] PreviewSaleRequest request, CancellationToken cancellationToken)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<SalePreviewDto>>(
            new PreviewSaleQuery(
                UserId!.Value,
                ActiveShopId!.Value,
                new InstantDiscount(request.SaleDiscount.Type, request.SaleDiscount.Value),
                request.Items.Select(i => new PreviewSaleLineQuery(
                    i.InventoryBatchId,
                    i.Barcode,
                    i.BatchNumber,
                    i.ItemName,
                    i.Quantity,
                    i.CostPrice,
                    i.SalesPrice,
                    i.Mrp,
                    i.TaxRatePercent,
                    i.IsPriceIncludingTax,
                    new InstantDiscount(i.ItemDiscount.Type, i.ItemDiscount.Value),
                    i.ClientLineKey,
                    i.HsnCode,
                    i.LineType,
                    i.ServiceId)).ToList()),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062
}
