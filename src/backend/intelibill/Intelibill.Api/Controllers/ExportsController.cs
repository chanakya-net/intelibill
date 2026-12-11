using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Api.Filters.Audit;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.ProfitLoss;
using Intelibill.Application.Features.Exports.ProfitLoss.Queries.ExportProfitLoss;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.Queries.ExportSales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/exports")]
[Authorize]
public sealed class ExportsController : AuthenticatedControllerBase
{
    public ExportsController(IMessageBus bus) : base(bus)
    {
    }

    [HttpGet("sales")]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(AuditActions.SyncExportDownloaded, "SalesExport", ExportKind = "Sales")]
    public async Task<IActionResult> ExportSales(
        [FromQuery] string format = "xlsx",
        [FromQuery] string level = "summary",
        [FromQuery] DateOnly? startDate = null,
        [FromQuery] DateOnly? endDate = null,
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        ErrorOr<SalesExportResult> result = SalesExportFormat.IsSupported(format)
            ? await Bus.InvokeAsync<ErrorOr<SalesExportResult>>(
                new ExportSalesQuery(UserId!.Value, ActiveShopId!.Value, format, level, startDate, endDate),
                cancellationToken)
            : Errors.Export.UnsupportedFormat;

        return result.ToActionResult(export =>
            File(export.Content, export.ContentType, export.FileName));
    }

    [HttpGet("profit-loss")]
    [Authorize(Policy = "OwnerOrManager")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(AuditActions.SyncExportDownloaded, "ProfitLossExport", ExportKind = "ProfitLoss")]
    public async Task<IActionResult> ExportProfitLoss(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string? type = null,
        [FromQuery] string? search = null,
        [FromQuery] string format = "xlsx",
        CancellationToken cancellationToken = default)
    {
        var auth = CheckAuthAndShop();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<ProfitLossExportResult>>(
            new ExportProfitLossQuery(
                UserId!.Value,
                ActiveShopId!.Value,
                from,
                to,
                type,
                search,
                format),
            cancellationToken);

        return result.ToActionResult(export =>
            File(export.Content, export.ContentType, export.FileName));
    }
}
