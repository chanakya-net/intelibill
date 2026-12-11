using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Api.Filters.Audit;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
using AdjustmentErrors = Intelibill.Domain.Common.Errors.Gstr3bAdjustment;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/gst-returns/gstr3b")]
[Authorize(Policy = "OwnerOrManager")]
public sealed class Gstr3bController(IMessageBus bus) : AuthenticatedControllerBase(bus)
{
    [HttpGet]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(AuditActions.ReportViewed, "Report", ReportKind = "Gstr3bWorksheet")]
    public async Task<IActionResult> GetWorksheet([FromQuery] string? period, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denial)
        {
            return denial;
        }

        if (!Gstr3bPeriod.TryParse(period, out var parsed))
        {
            return Problems(Errors.Gstr3b.PeriodInvalid);
        }

        var result = await Bus.InvokeAsync<ErrorOr<Gstr3bWorksheetDto>>(
            new GetGstr3bWorksheetQuery(ActiveShopId!.Value, UserId!.Value, parsed), ct);
        return result.ToActionResult(Ok);
    }

    [HttpGet("export")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(AuditActions.GstReturnFileDownloaded, "GstReturn", ExportKind = "Gstr3b")]
    public async Task<IActionResult> Export(
        [FromQuery] string? period, [FromQuery] string? format, [FromQuery] string? view, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denial)
        {
            return denial;
        }

        if (!Gstr3bPeriod.TryParse(period, out var parsed))
        {
            return Problems(Errors.Gstr3b.PeriodInvalid);
        }

        var result = await Bus.InvokeAsync<ErrorOr<Gstr3bExportResult>>(
            new ExportGstr3bWorksheetQuery(ActiveShopId!.Value, UserId!.Value, parsed, format ?? string.Empty, view), ct);
        if (result.IsError)
        {
            return result.Errors.ToProblemResult();
        }

        var export = result.Value;
        Response.Headers["X-Gst-Figures-Hash"] = export.FiguresHash;
        return File(export.Content, export.ContentType, export.FileName);
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{period}/adjustments")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> Record(string period, [FromBody] RecordGstr3bAdjustmentRequest request, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denial)
        {
            return denial;
        }

        if (!Gstr3bPeriod.TryParse(period, out var parsed))
        {
            return Problems(Errors.Gstr3b.PeriodInvalid);
        }

        if (!TryParseEnum<Gstr3bRowCode>(request.Row, out var row))
        {
            return Problems(AdjustmentErrors.RowNotAdjustable);
        }

        if (!TryParseEnum<Gstr3bAdjustmentBasis>(request.Basis, out var basis))
        {
            return Problems(AdjustmentErrors.BasisNotAllowed);
        }

        var amounts = new Gstr3bAmounts(request.TaxableValue.GetValueOrDefault(),
            request.Igst, request.Cgst, request.Sgst, request.Cess);
        var command = new RecordGstr3bAdjustmentCommand(
            Actor(), request.OperationId, parsed, row, basis, amounts, request.Reason, request.RcmDocumentId, request.OffsetReference);
        var result = await Bus.InvokeAsync<ErrorOr<Gstr3bAdjustmentDto>>(command, ct);
        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("adjustments/{adjustmentId:guid}/reverse")]
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<IActionResult> Reverse(Guid adjustmentId, [FromBody] ReverseGstr3bAdjustmentRequest request, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } denial)
        {
            return denial;
        }

        var command = new ReverseGstr3bAdjustmentCommand(Actor(), request.OperationId, adjustmentId, request.Reason);
        var result = await Bus.InvokeAsync<ErrorOr<Gstr3bAdjustmentDto>>(command, ct);
        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

    private Gstr3bActor Actor() => new(ActiveShopId!.Value, UserId!.Value, SessionClaims.TryRead(User));

    private static IActionResult Problems(Error error) => new List<Error> { error }.ToProblemResult();

    private static bool TryParseEnum<T>(string? text, out T value) where T : struct, Enum =>
        Enum.TryParse(text, ignoreCase: true, out value)
        && Enum.IsDefined(value)
        && string.Equals(text, value.ToString(), StringComparison.OrdinalIgnoreCase);
}
