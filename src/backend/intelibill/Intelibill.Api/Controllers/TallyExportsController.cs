using System.Globalization;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Api.Filters.Audit;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Exports.Tally;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/exports/tally")]
[Authorize(Policy = "OwnerOrManager")]
public sealed class TallyExportsController(IMessageBus bus) : AuthenticatedControllerBase(bus)
{
    [HttpGet]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(AuditActions.TallyExportFileDownloaded, "TallyExport", ExportKind = "Tally")]
    public async Task<IActionResult> Export(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] string scope = "All",
        CancellationToken ct = default)
    {
        if (CheckAuthAndShop() is { } auth)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<TallyExportFile>>(
            new ExportTallyQuery(ActiveShopId!.Value, UserId!.Value, new TallyExportSelection(from, to, scope, "Full")), ct);
        return result.ToActionResult(Download);
    }

    [HttpPost("batches")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(AuditActions.TallyExportFileDownloaded, "TallyExportBatch", ExportKind = "TallyBatch")]
    public async Task<IActionResult> CreateBatch([FromBody] TallyExportSelection selection, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } auth)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<TallyExportFile>>(
            new CreateTallyExportBatchCommand(ActiveShopId!.Value, UserId!.Value, selection), ct);
        return result.ToActionResult(Download);
    }

    [HttpGet("batches")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> History(
        [FromQuery] string? cursor = null,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        if (CheckAuthAndShop() is { } auth)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<TallyExportHistory>>(
            new GetTallyExportBatchesQuery(ActiveShopId!.Value, UserId!.Value, cursor, pageSize), ct);
        return result.ToActionResult(Ok);
    }

    [HttpGet("batches/{id:guid}/file")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(
        AuditActions.TallyExportFileDownloaded,
        "TallyExportBatch",
        EntityIdRouteKey = "id",
        ExportKind = "TallyBatch")]
    public async Task<IActionResult> GetFile(Guid id, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } auth)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<TallyExportFile>>(
            new GetTallyExportBatchFileQuery(ActiveShopId!.Value, UserId!.Value, id), ct);
        return result.ToActionResult(Download);
    }

    // POST, not GET: the export records a batch, takes locks and freezes party ledger names. The date stays a query
    // parameter so the request shape matches the other Tally downloads.
    [HttpPost("opening-balances")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(AuditActions.TallyExportFileDownloaded, "TallyExportBatch", ExportKind = "TallyOpeningBalances")]
    public async Task<IActionResult> OpeningBalances([FromQuery] DateOnly asOf, CancellationToken ct)
    {
        if (CheckAuthAndShop() is { } auth)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<TallyExportFile>>(
            new ExportTallyOpeningBalancesQuery(ActiveShopId!.Value, UserId!.Value, asOf), ct);
        return result.ToActionResult(Download);
    }

    private FileContentResult Download(TallyExportFile export)
    {
        if (export.BatchId is { } batch)
        {
            Response.Headers["X-Tally-Batch-Id"] = batch.ToString("D");
        }

        Response.Headers["X-Tally-Master-Count"] = export.MasterCount.ToString(CultureInfo.InvariantCulture);
        Response.Headers["X-Tally-Voucher-Count"] = export.VoucherCount.ToString(CultureInfo.InvariantCulture);
        Response.Headers["X-Tally-Alter-Count"] = export.AlterCount.ToString(CultureInfo.InvariantCulture);
        Response.Headers["X-Tally-Cancel-Count"] = export.CancelCount.ToString(CultureInfo.InvariantCulture);
        return File(export.Content, export.ContentType, export.FileName);
    }
}
