using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal sealed class AuditSearchExportStreamingProducer(
    IAuditBlobReader blobReader,
    IOptions<FileStorageOptions> storageOptions) : IExportStreamingProducer
{
    private const string ZipContentType = "application/zip";
    private const string CsvContentType = "text/csv; charset=utf-8";
    private const string NdjsonContentType = "application/x-ndjson";
    private const string CsvHeader =
        "occurredAt,id,action,category,actorKind,actorUserId,actorRole,deviceId," +
        "entityType,entityId,traceId,changes,summary,context,truncated";
    private const int TempBufferSize = 65536;

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public ExportJobKind Kind => ExportJobKind.AuditSearch;

    public async Task<ErrorOr<ExportJobProducedArtifact>> ProduceAsync(
        ExportJobExecutionContext context,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var parsed = ParseParameters(context.ParametersJson);
        if (parsed.IsError)
        {
            return parsed.Errors;
        }

        var request = parsed.Value;
        var counts = request.Format switch
        {
            AuditSearchOutputFormat.Csv => await WriteCsvOnlyAsync(context.ShopId, request.Filter, destination, cancellationToken),
            AuditSearchOutputFormat.Ndjson => await WriteNdjsonOnlyAsync(context.ShopId, request.Filter, destination, cancellationToken),
            _ => await WriteZipBundleAsync(context.JobId, context.ShopId, request.Filter, destination, cancellationToken),
        };

        var fromDate = DateOnly.FromDateTime(request.Filter.From.UtcDateTime);
        var toDate = DateOnly.FromDateTime(request.Filter.To.UtcDateTime);
        var (fileName, contentType) = BuildFileDescriptor(fromDate, toDate, request.Format);
        var metadataJson = JsonSerializer.Serialize(new
        {
            eventCount = counts.EventCount,
            daysScanned = counts.DaysScanned,
            duplicateEventsSkipped = counts.DuplicatesSkipped,
        });

        return new ExportJobProducedArtifact(fileName, contentType, metadataJson);
    }

    private async Task<ScanCounts> WriteZipBundleAsync(
        Guid jobId,
        Guid shopId,
        AuditEventFilter filter,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var tempDirectory = storageOptions.Value.ResolveTempDirectory();
        Directory.CreateDirectory(tempDirectory);
        var csvTempPath = Path.Combine(tempDirectory, $"audit-csv-{jobId:N}-{Guid.NewGuid():N}.tmp");

        try
        {
            ScanCounts counts;
            using var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);

            // Stream NDJSON straight into entry 1 while writing CSV to a temp file in one blob pass.
            var ndjsonEntry = archive.CreateEntry("audit-events.ndjson", CompressionLevel.Optimal);
            await using (var ndjsonStream = ndjsonEntry.Open())
            await using (var ndjsonWriter = new StreamWriter(ndjsonStream, Utf8NoBom, leaveOpen: true))
            await using (var csvTempStream = new FileStream(
                csvTempPath,
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.None,
                TempBufferSize,
                FileOptions.Asynchronous))
            await using (var csvWriter = new StreamWriter(csvTempStream, Utf8NoBom, leaveOpen: true))
            {
                await csvWriter.WriteLineAsync(CsvHeader);
                counts = await ScanDaysAsync(
                    shopId,
                    filter,
                    async (parsed, ct) =>
                    {
                        await ndjsonWriter.WriteLineAsync(parsed.RawPayload.AsMemory(), ct);
                        await csvWriter.WriteLineAsync(FormatCsvRow(parsed.Dto).AsMemory(), ct);
                    },
                    cancellationToken);

                await ndjsonWriter.FlushAsync(cancellationToken);
                await csvWriter.FlushAsync(cancellationToken);
            }

            var csvEntry = archive.CreateEntry("audit-events.csv", CompressionLevel.Optimal);
            await using (var csvEntryStream = csvEntry.Open())
            await using (var csvReadStream = new FileStream(
                csvTempPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                TempBufferSize,
                FileOptions.Asynchronous))
            {
                await csvReadStream.CopyToAsync(csvEntryStream, cancellationToken);
            }

            return counts;
        }
        finally
        {
            TryDeleteTempFile(csvTempPath);
        }
    }

    private async Task<ScanCounts> WriteCsvOnlyAsync(
        Guid shopId,
        AuditEventFilter filter,
        Stream destination,
        CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(destination, Utf8NoBom, leaveOpen: true);
        await writer.WriteLineAsync(CsvHeader);

        var counts = await ScanDaysAsync(
            shopId,
            filter,
            (parsed, ct) => writer.WriteLineAsync(FormatCsvRow(parsed.Dto).AsMemory(), ct),
            cancellationToken);

        await writer.FlushAsync(cancellationToken);
        return counts;
    }

    private async Task<ScanCounts> WriteNdjsonOnlyAsync(
        Guid shopId,
        AuditEventFilter filter,
        Stream destination,
        CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(destination, Utf8NoBom, leaveOpen: true);

        var counts = await ScanDaysAsync(
            shopId,
            filter,
            (parsed, ct) => writer.WriteLineAsync(parsed.RawPayload.AsMemory(), ct),
            cancellationToken);

        await writer.FlushAsync(cancellationToken);
        return counts;
    }

    private async Task<ScanCounts> ScanDaysAsync(
        Guid shopId,
        AuditEventFilter filter,
        Func<ParsedAuditEvent, CancellationToken, Task> onEvent,
        CancellationToken cancellationToken)
    {
        var fromDay = DateOnly.FromDateTime(filter.From.UtcDateTime);
        var toDay = DateOnly.FromDateTime(filter.To.UtcDateTime);
        var deduplicator = new AuditEventDeduplicator();
        var eventCount = 0;
        var daysScanned = 0;
        var duplicatesSkipped = 0;

        for (var day = fromDay; day <= toDay; day = day.AddDays(1))
        {
            daysScanned++;
            await foreach (var line in blobReader.ReadDayLinesAsync(shopId, day, cancellationToken))
            {
                if (!AuditEventParser.TryParse(line, out var parsed) || parsed is null)
                {
                    continue;
                }

                if (!deduplicator.TryMarkSeen(parsed.EventId))
                {
                    duplicatesSkipped++;
                    continue;
                }

                if (!AuditEventParser.Matches(parsed, filter))
                {
                    continue;
                }

                await onEvent(parsed, cancellationToken);
                eventCount++;
            }
        }

        return new ScanCounts(eventCount, daysScanned, duplicatesSkipped);
    }

    internal static string FormatCsvRow(AuditEventDto dto)
    {
        var changesJson = dto.Changes is { Count: > 0 } ? JsonSerializer.Serialize(dto.Changes) : string.Empty;
        var summaryJson = dto.Summary is { Count: > 0 } ? JsonSerializer.Serialize(dto.Summary) : string.Empty;
        var contextJson = dto.Context is { Count: > 0 } ? JsonSerializer.Serialize(dto.Context) : string.Empty;
        var truncatedText = dto.Truncated == true ? "true" : "false";

        return string.Join(
            ',',
            EscapeCsv(dto.OccurredAt),
            EscapeCsv(dto.Id),
            EscapeCsv(dto.Action),
            EscapeCsv(dto.Category),
            EscapeCsv(dto.Actor.Kind),
            EscapeCsv(dto.Actor.UserId),
            EscapeCsv(dto.Actor.Role),
            EscapeCsv(dto.Actor.DeviceId),
            EscapeCsv(dto.Entity.Type),
            EscapeCsv(dto.Entity.Id),
            EscapeCsv(dto.TraceId),
            EscapeCsv(changesJson),
            EscapeCsv(summaryJson),
            EscapeCsv(contextJson),
            truncatedText);
    }

    private static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var needsQuoting = value.Contains(',', StringComparison.Ordinal)
            || value.Contains('"', StringComparison.Ordinal)
            || value.Contains('\n', StringComparison.Ordinal)
            || value.Contains('\r', StringComparison.Ordinal);

        return needsQuoting
            ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : value;
    }

    private static (string FileName, string ContentType) BuildFileDescriptor(
        DateOnly fromDate,
        DateOnly toDate,
        AuditSearchOutputFormat format)
    {
        var baseName = string.Create(
            CultureInfo.InvariantCulture,
            $"audit-search-{fromDate:yyyy-MM-dd}-to-{toDate:yyyy-MM-dd}");

        return format switch
        {
            AuditSearchOutputFormat.Csv => ($"{baseName}.csv", CsvContentType),
            AuditSearchOutputFormat.Ndjson => ($"{baseName}.ndjson", NdjsonContentType),
            _ => ($"{baseName}.zip", ZipContentType),
        };
    }

    private static ErrorOr<AuditSearchParameters> ParseParameters(string parametersJson)
    {
        var parsedDoc = ExportJobParameterReader.ParseObject(parametersJson);
        if (parsedDoc.IsError)
        {
            return parsedDoc.Errors;
        }

        using var document = parsedDoc.Value;
        var root = document.RootElement;

        if (!ExportJobParameterReader.TryGetRequiredString(root, "from", out var rawFrom)
            || !ExportJobParameterValidator.TryParseAuditBoundary(rawFrom, isEndOfDay: false, out var from)
            || !ExportJobParameterReader.TryGetRequiredString(root, "to", out var rawTo)
            || !ExportJobParameterValidator.TryParseAuditBoundary(rawTo, isEndOfDay: true, out var to))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (from > to)
        {
            return Errors.Audit.InvalidDateRange;
        }

        if ((to - from) > TimeSpan.FromDays(ExportJobParameterValidator.MaxAuditSearchRangeDays))
        {
            return Errors.Audit.SearchRangeTooLarge;
        }

        if (!ExportJobParameterReader.TryGetOptionalString(root, "action", out var action)
            || !ExportJobParameterReader.TryGetOptionalString(root, "entityType", out var entityType)
            || !ExportJobParameterReader.TryGetOptionalString(root, "entityId", out var entityId)
            || !ExportJobParameterReader.TryGetOptionalString(root, "actorUserId", out var rawActor)
            || !ExportJobParameterReader.TryGetOptionalString(root, "format", out var rawFormat))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        Guid? actorUserId = null;
        if (rawActor is not null)
        {
            if (!Guid.TryParse(rawActor, out var parsedActor) || parsedActor == Guid.Empty)
            {
                return Errors.ExportJob.InvalidParameters;
            }

            actorUserId = parsedActor;
        }

        if (!TryParseFormat(rawFormat, out var format))
        {
            return Errors.Export.UnsupportedFormat;
        }

        var filter = new AuditEventFilter(from, to, action, entityType, entityId, actorUserId);
        return new AuditSearchParameters(filter, format);
    }

    private static bool TryParseFormat(string? raw, out AuditSearchOutputFormat format)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw, "zip", StringComparison.OrdinalIgnoreCase))
        {
            format = AuditSearchOutputFormat.Zip;
            return true;
        }

        if (string.Equals(raw, "csv", StringComparison.OrdinalIgnoreCase))
        {
            format = AuditSearchOutputFormat.Csv;
            return true;
        }

        if (string.Equals(raw, "ndjson", StringComparison.OrdinalIgnoreCase))
        {
            format = AuditSearchOutputFormat.Ndjson;
            return true;
        }

        format = AuditSearchOutputFormat.Zip;
        return false;
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private enum AuditSearchOutputFormat
    {
        Zip,
        Csv,
        Ndjson,
    }

    private sealed record AuditSearchParameters(AuditEventFilter Filter, AuditSearchOutputFormat Format);

    private readonly record struct ScanCounts(int EventCount, int DaysScanned, int DuplicatesSkipped);
}
