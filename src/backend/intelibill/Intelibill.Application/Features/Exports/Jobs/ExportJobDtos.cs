using System.Globalization;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Exports.Jobs;

public sealed record ExportJobDto(
    Guid Id,
    Guid ShopId,
    ExportJobKind Kind,
    ExportJobState State,
    string OperationKey,
    JsonElement Parameters,
    Guid RequestedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? ExpiresAt,
    string? FileName,
    string? ContentType,
    long? SizeBytes,
    string? ContentSha256,
    JsonElement ResultMetadata,
    string? ErrorCode,
    string? ErrorMessage,
    bool CanDownload);

public sealed record ExportJobListResponse(
    IReadOnlyList<ExportJobDto> Items,
    string? NextCursor);

public sealed record ExportJobFileDownload(
    Stream Content,
    string ContentType,
    string FileName,
    string ContentSha256,
    IReadOnlyDictionary<string, string> ExtraHeaders);

internal sealed record ExportJobCursor(DateTimeOffset CreatedAt, Guid Id)
{
    public static string Encode(ExportJob job) =>
        string.Create(CultureInfo.InvariantCulture, $"{job.CreatedAt.UtcTicks}.{job.Id:N}");

    public static ExportJobCursor? TryParse(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return null;
        }

        var parts = cursor.Split('.');
        if (parts.Length != 2)
        {
            return null;
        }

        if (!long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks))
        {
            return null;
        }

        if (ticks < DateTimeOffset.MinValue.Ticks || ticks > DateTimeOffset.MaxValue.Ticks)
        {
            return null;
        }

        if (!Guid.TryParseExact(parts[1], "N", out var id))
        {
            return null;
        }

        return new ExportJobCursor(new DateTimeOffset(ticks, TimeSpan.Zero), id);
    }
}

public static class ExportJobMapper
{
    private static readonly JsonElement EmptyObject = ParseObjectOrEmpty("{}");

#pragma warning disable CA1062 // An explicit null guard on job would change exception behavior.
    public static ExportJobDto ToDto(ExportJob job, DateTimeOffset now) => new(
        job.Id,
        job.ShopId,
        job.Kind,
        job.State,
        job.OperationKey,
        ParseObjectOrEmpty(job.ParametersJson),
        job.RequestedBy,
        job.CreatedAt,
        job.StartedAt,
        job.CompletedAt,
        job.ExpiresAt,
        job.FileName,
        job.ContentType,
        job.SizeBytes,
        job.ContentSha256,
        string.IsNullOrWhiteSpace(job.ResultMetadataJson)
            ? EmptyObject
            : ParseObjectOrEmpty(job.ResultMetadataJson),
        job.ErrorCode,
        job.ErrorMessage,
        job.CanDownloadAt(now));
#pragma warning restore CA1062

    private static JsonElement ParseObjectOrEmpty(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
