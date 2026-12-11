using Intelibill.Api.Extensions;
using Intelibill.Api.Filters;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.GstCataloguePreparation;
using Intelibill.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

public sealed record RetryGstCatalogueScanHttpRequest(bool IncludeNeedsReview = false);

[ApiController]
[Route("api/shops/{shopId:guid}/gst-catalogue-preparation")]
[Authorize(Policy = "OwnerOnly")]
public sealed class GstCataloguePreparationController(IMessageBus bus) : AuthenticatedControllerBase(bus)
{
    [HttpPost("scans")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> StartScan(
        Guid shopId,
        [FromBody] StartGstCatalogueScanRequest? request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<GstCatalogueScanSummaryDto>>(
            new StartGstCatalogueScanCommand(
                UserId!.Value,
                shopId,
                request ?? new StartGstCatalogueScanRequest())
            { Session = SessionClaims.TryRead(User) },
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpGet("scans/latest")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<IActionResult> GetLatestScan(Guid shopId, CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<GstCatalogueScanSummaryDto?>>(
            new GetLatestGstCatalogueScanQuery(UserId!.Value, shopId) { Session = SessionClaims.TryRead(User) },
            cancellationToken);

        return result.ToActionResult(scan => scan is null ? NoContent() : Ok(scan));
    }

#pragma warning disable IB1004 // Preserve action parameter names and binding sources.
    [HttpGet("scans/{scanId:guid}")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<IActionResult> GetScan(
        Guid shopId,
        Guid scanId,
        [FromQuery] GstCatalogueScanRowStatus? status = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default)
#pragma warning restore IB1004
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<GstCatalogueScanDetailsDto>>(
            new GetGstCatalogueScanQuery(UserId!.Value, shopId, scanId, status, search, page, pageSize)
            {
                Session = SessionClaims.TryRead(User),
            },
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpPost("scans/{scanId:guid}/retry")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> RetryScan(
        Guid shopId,
        Guid scanId,
        [FromBody] RetryGstCatalogueScanHttpRequest? request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<GstCatalogueScanSummaryDto>>(
            new RetryGstCatalogueScanCommand(
                UserId!.Value,
                shopId,
                scanId,
                request?.IncludeNeedsReview ?? false)
            { Session = SessionClaims.TryRead(User) },
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpPost("scans/{scanId:guid}/preview-apply")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<IActionResult> PreviewBulkApply(
        Guid shopId,
        Guid scanId,
        [FromBody] PreviewBulkGstApplyRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<BulkGstApplyPreviewDto>>(
            new PreviewBulkGstApplyQuery(UserId!.Value, shopId, scanId, request)
            {
                Session = SessionClaims.TryRead(User),
            },
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpPost("scans/{scanId:guid}/bulk-apply")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    [SuspensionAtSource]
    public async Task<IActionResult> ExecuteBulkApply(
        Guid shopId,
        Guid scanId,
        [FromBody] ExecuteBulkGstApplyRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<BulkGstApplyResultDto>>(
            new ExecuteBulkGstApplyCommand(UserId!.Value, shopId, scanId, request)
            {
                Session = SessionClaims.TryRead(User),
            },
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpGet("bulk-applies/{bulkApplyId:guid}")]
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<IActionResult> GetBulkApply(
        Guid shopId,
        Guid bulkApplyId,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<BulkGstApplyResultDto>>(
            new GetBulkGstApplyQuery(UserId!.Value, shopId, bulkApplyId)
            {
                Session = SessionClaims.TryRead(User),
            },
            cancellationToken);

        return result.ToActionResult(Ok);
    }
}
