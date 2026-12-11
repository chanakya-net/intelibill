using System.Globalization;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Storage;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Exports.Jobs.Queries.DownloadExportJobFile;

public sealed record DownloadExportJobFileQuery(Guid ShopId, Guid ActorUserId, Guid JobId);

public sealed class DownloadExportJobFileQueryHandler(
    IShopRepository shopRepository,
    IExportJobRepository exportJobRepository,
    ITenantFileStore fileStore,
    TimeProvider clock)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<ExportJobFileDownload>> HandleAsync(
        DownloadExportJobFileQuery query,
        CancellationToken cancellationToken)
    {
        var role = await shopRepository.GetActiveRoleAsync(
            query.ActorUserId,
            query.ShopId,
            cancellationToken);
        if (role is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Export.UserIsNotOwnerOrManager;
        }

        var job = await exportJobRepository.GetByIdForShopAsync(
            query.ShopId,
            query.JobId,
            cancellationToken);
        if (job is null)
        {
            return Errors.ExportJob.NotFound;
        }

        if (job.Kind == ExportJobKind.AuditSearch && role != ShopRole.Owner)
        {
            return Errors.Audit.OwnerOnly;
        }

        if (job.State is ExportJobState.Queued or ExportJobState.Running or ExportJobState.Failed)
        {
            return Errors.ExportJob.NotReady;
        }

        var now = clock.GetUtcNow();
        if (job.State == ExportJobState.Expired
            || string.IsNullOrWhiteSpace(job.StorageKey)
            || (job.ExpiresAt.HasValue && job.ExpiresAt.Value <= now))
        {
            return Errors.ExportJob.Expired;
        }

        var file = await fileStore.OpenReadAsync(query.ShopId, job.StorageKey, cancellationToken);
        if (file is null)
        {
            return Errors.ExportJob.FileMissing;
        }

        var extraHeaders = ExtractResponseHeaders(job.ResultMetadataJson);
        return new ExportJobFileDownload(
            file.Content,
            job.ContentType ?? file.ContentType,
            job.FileName ?? $"export-{job.Id:N}",
            job.ContentSha256 ?? string.Empty,
            extraHeaders);
    }
#pragma warning restore CA1062

    internal static Dictionary<string, string> ExtractResponseHeaders(string? resultMetadataJson)
    {
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(resultMetadataJson))
        {
            return headers;
        }

        using var document = JsonDocument.Parse(resultMetadataJson);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return headers;
        }

        AddStringHeader(root, headers, "X-Gst-Figures-Hash", "gstFiguresHash", "figuresHash");
        AddStringHeader(root, headers, "X-Tally-Batch-Id", "tallyBatchId", "batchId");
        AddIntHeader(root, headers, "X-Tally-Master-Count", "masterCount");
        AddIntHeader(root, headers, "X-Tally-Voucher-Count", "voucherCount");
        AddIntHeader(root, headers, "X-Tally-Alter-Count", "alterCount");
        AddIntHeader(root, headers, "X-Tally-Cancel-Count", "cancelCount");
        return headers;
    }

    private static void AddStringHeader(
        JsonElement root,
        Dictionary<string, string> headers,
        string headerName,
        params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            if (root.TryGetProperty(propertyName, out var element)
                && element.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(element.GetString()))
            {
                headers[headerName] = element.GetString()!;
                return;
            }
        }
    }

    private static void AddIntHeader(
        JsonElement root,
        Dictionary<string, string> headers,
        string headerName,
        string propertyName)
    {
        if (root.TryGetProperty(propertyName, out var element)
            && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt32(out var value))
        {
            headers[headerName] = value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
