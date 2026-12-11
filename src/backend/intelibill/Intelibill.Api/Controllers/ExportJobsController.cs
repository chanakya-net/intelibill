using System.Text.Json;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Api.Filters.Audit;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Application.Features.Exports.Jobs.Commands.RequestExportJob;
using Intelibill.Application.Features.Exports.Jobs.Queries.DownloadExportJobFile;
using Intelibill.Application.Features.Exports.Jobs.Queries.GetExportJob;
using Intelibill.Application.Features.Exports.Jobs.Queries.ListExportJobs;
using Intelibill.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

public sealed record CreateExportJobRequest(
    string OperationKey,
    ExportJobKind Kind,
    JsonElement? Parameters);

[ApiController]
[Route("api/exports/jobs")]
[Authorize(Policy = "OwnerOrManager")]
public sealed class ExportJobsController(IMessageBus bus) : AuthenticatedControllerBase(bus)
{
    private static readonly JsonElement EmptyParameters = ParseEmptyObject();

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> Create(
        [FromBody] CreateExportJobRequest request,
        CancellationToken cancellationToken = default)
    {
        if (CheckAuthAndShop() is { } auth)
        {
            return auth;
        }

        var parameters = request.Parameters ?? EmptyParameters;
        var result = await Bus.InvokeAsync<ErrorOr<ExportJobDto>>(
            new RequestExportJobCommand(
                ActiveShopId!.Value,
                UserId!.Value,
                request.OperationKey,
                request.Kind,
                parameters),
            cancellationToken);

        return result.ToActionResult(job => Accepted($"/api/exports/jobs/{job.Id:D}", job));
    }
#pragma warning restore CA1062

    [HttpGet]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> List(
        [FromQuery] int limit = 25,
        [FromQuery] string? cursor = null,
        [FromQuery] ExportJobState? state = null,
        [FromQuery] ExportJobKind? kind = null,
        CancellationToken cancellationToken = default)
    {
        if (CheckAuthAndShop() is { } auth)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<ExportJobListResponse>>(
            new ListExportJobsQuery(
                ActiveShopId!.Value,
                UserId!.Value,
                limit,
                cursor,
                state,
                kind),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpGet("{id:guid}")]
    [LicenceAction(LicenceAction.History)]
    public async Task<IActionResult> GetById(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (CheckAuthAndShop() is { } auth)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<ExportJobDto>>(
            new GetExportJobQuery(ActiveShopId!.Value, UserId!.Value, id),
            cancellationToken);

        return result.ToActionResult(Ok);
    }

    [HttpGet("{id:guid}/file")]
    [LicenceAction(LicenceAction.History)]
    [AuditedRead(
        AuditActions.ExportJobFileDownloaded,
        "ExportJob",
        EntityIdRouteKey = "id",
        ExportKind = "ExportJob")]
    public async Task<IActionResult> DownloadFile(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (CheckAuthAndShop() is { } auth)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr<ExportJobFileDownload>>(
            new DownloadExportJobFileQuery(ActiveShopId!.Value, UserId!.Value, id),
            cancellationToken);

        return result.ToActionResult(StreamFile);
    }

    private FileStreamResult StreamFile(ExportJobFileDownload download)
    {
        if (!string.IsNullOrWhiteSpace(download.ContentSha256))
        {
            Response.Headers["X-Export-Sha256"] = download.ContentSha256;
        }

        foreach (var (name, value) in download.ExtraHeaders)
        {
            Response.Headers[name] = value;
        }

        return File(download.Content, download.ContentType, download.FileName);
    }

    private static JsonElement ParseEmptyObject()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }
}
