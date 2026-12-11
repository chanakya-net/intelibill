using System.Text.Json;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Api.Filters.Audit;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.GstReturns.Gstr2b.Commands;
using Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;
using Intelibill.Application.Features.GstReturns.Gstr2b.Queries;
using Intelibill.Domain.ValueObjects;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Authorize(Policy = "OwnerOrManager")]
[Route("api/gst-returns/gstr2b")]
public sealed class Gstr2bController(IMessageBus bus) : AuthenticatedControllerBase(bus)
{
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("imports")]
    [RequestSizeLimit(Gstr2bUploadLimits.MaxBodyBytes)]
    [LicenceAction(LicenceAction.SourceCorrection)]
    [SuspensionAtSource(CheckRecovery = true)]
    public async Task<IActionResult> Import(Gstr2bImportRequest request, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var parsed = ParsePeriod(request.Period);
        if (parsed.IsError)
        {
            return parsed.Errors.ToProblemResult();
        }

        if (!string.Equals(request.Format, "json", StringComparison.OrdinalIgnoreCase))
        {
            return new List<Error> { Errors.Gstr2b.UnsupportedFormat }.ToProblemResult();
        }

        if (request.Document.ValueKind != JsonValueKind.Object)
        {
            return new List<Error> { Errors.Gstr2b.UploadInvalid }.ToProblemResult();
        }

        var command = new ImportGstr2bCommand(Actor(), parsed.Value, request.OperationId, request.Document.GetRawText());
        var result = await Bus.InvokeAsync<ErrorOr<Gstr2bImportDto>>(command, ct);
        return result.ToActionResult(value => Ok(value));
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{period}/rematch")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    [SuspensionAtSource(CheckRecovery = true)]
    public async Task<IActionResult> Rematch(string period, Gstr2bRematchRequest request, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var parsed = ParsePeriod(period);
        if (parsed.IsError)
        {
            return parsed.Errors.ToProblemResult();
        }

        var result = await Bus.InvokeAsync<ErrorOr<Gstr2bImportDto>>(
            new RematchGstr2bCommand(Actor(), parsed.Value, request.OperationId), ct);
        return result.ToActionResult(value => Ok(value));
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("cases/{caseId:guid}/actions")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    [SuspensionAtSource(CheckRecovery = true)]
    public async Task<IActionResult> TakeAction(Guid caseId, Gstr2bCaseActionRequest request, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var command = new TakeGstr2bCaseActionCommand(
            Actor(), caseId, request.OperationId, request.ExpectedVersion, request.Action, request.Reason,
            request.SupplierBillId, request.Gstr2bLineId, request.IneligibilityReason);
        var result = await Bus.InvokeAsync<ErrorOr<Gstr2bCaseDto>>(command, ct);
        return result.ToActionResult(value => Ok(value));
    }
#pragma warning restore CA1062

    [HttpGet("summary")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(AuditActions.ReportViewed, "Report", ReportKind = "Gstr2bSummary")]
    public Task<IActionResult> GetSummary([FromQuery] string period, CancellationToken ct) =>
        ReadAsync<Gstr2bSummaryDto>(period, (shop, actor, month) => new GetGstr2bSummaryQuery(shop, actor, month), ct);

    [HttpGet("imports")]
    [LicenceAction(LicenceAction.History)]
    public Task<IActionResult> GetImports([FromQuery] string period, CancellationToken ct) =>
        ReadAsync<Gstr2bImportDto[]>(period, (shop, actor, month) => new GetGstr2bImportsQuery(shop, actor, month), ct);

    [HttpGet("matches")]
    [LicenceAction(LicenceAction.History)]
    public Task<IActionResult> GetMatches([FromQuery] string period, [FromQuery] Gstr2bPageRequest filter, CancellationToken ct) =>
        ReadAsync<Gstr2bPageDto<Gstr2bMatchDto>>(
            period,
            (shop, actor, month) => new GetGstr2bMatchesQuery(shop, actor, month, filter.Outcome, filter.Page, filter.PageSize),
            ct);

    [HttpGet("cases")]
    [LicenceAction(LicenceAction.History)]
    public Task<IActionResult> GetCases([FromQuery] string period, [FromQuery] Gstr2bCasePageRequest filter, CancellationToken ct) =>
        ReadAsync<Gstr2bPageDto<Gstr2bCaseDto>>(period, (shop, actor, month) => new GetGstr2bCasesQuery(
            shop, actor, month, filter.Status, filter.Outcome, filter.SupplierGstin, filter.Page, filter.PageSize), ct);

    [HttpGet("cases/{caseId:guid}")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetCase(Guid caseId, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var result = await Bus.InvokeAsync<ErrorOr<Gstr2bCaseDto>>(
            new GetGstr2bCaseQuery(ActiveShopId!.Value, UserId!.Value, caseId), ct);
        return result.ToActionResult(value => Ok(value));
    }

    [HttpGet("export")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(AuditActions.Gstr2bSourceDownloaded, "Gstr2b", ExportKind = "Gstr2b")]
    public async Task<IActionResult> Export(
        [FromQuery] string period, [FromQuery] string kind, [FromQuery] string format, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var parsed = ParsePeriod(period);
        if (parsed.IsError)
        {
            return parsed.Errors.ToProblemResult();
        }

        var exportKind = kind switch
        {
            "reconciliation" => Gstr2bExportKind.Reconciliation,
            "ims-advice" => Gstr2bExportKind.ImsAdvice,
            _ => (Gstr2bExportKind?)null,
        };
        if (exportKind is null || format != "xlsx")
        {
            return new List<Error> { Errors.Gstr2b.ExportInvalid }.ToProblemResult();
        }

        var result = await Bus.InvokeAsync<ErrorOr<Gstr2bExportDto>>(
            new ExportGstr2bQuery(ActiveShopId!.Value, UserId!.Value, parsed.Value, exportKind.Value), ct);
        return result.ToActionResult(file => File(file.Content, file.ContentType, file.FileName));
    }

    private async Task<IActionResult> ReadAsync<T>(string period, Func<Guid, Guid, GstReturnMonth, object> query, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denied)
        {
            return denied;
        }

        var parsed = ParsePeriod(period);
        if (parsed.IsError)
        {
            return parsed.Errors.ToProblemResult();
        }

        var result = await Bus.InvokeAsync<ErrorOr<T>>(query(ActiveShopId!.Value, UserId!.Value, parsed.Value), ct);
        return result.ToActionResult(value => Ok(value));
    }

    private Gstr2bActor Actor() => new(ActiveShopId!.Value, UserId!.Value, SessionClaims.TryRead(User));

    private static ErrorOr<GstReturnMonth> ParsePeriod(string? period) =>
        GstReturnMonth.TryParse(period, out var parsed) && parsed.IsValidGstPeriod ? parsed : Errors.GstReturn.PeriodInvalid;
}
