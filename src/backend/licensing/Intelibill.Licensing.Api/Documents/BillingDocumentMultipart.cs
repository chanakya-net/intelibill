using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Documents;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Intelibill.Licensing.Api.Documents;

internal static class BillingDocumentMultipart
{
    internal const int CommandLimit = 2048;
    internal const int SupersedeCommandLimit = 8192;
    private const int ContentLimit = BillingDocumentMetadataValidator.MaxBytes;
    private const int OverheadLimit = 16 * 1024;

    private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    internal sealed record UploadParts<TCommand>(TCommand Command, string? FileName, byte[] Content)
    {
        public override string ToString() => "[REDACTED]";
    }

    internal static Task<ErrorOr<UploadParts<UploadBillingDocument>>> ReadAsync(HttpContext context) =>
        ReadAsync<UploadBillingDocument>(context, CommandLimit);

    internal static Task<ErrorOr<UploadParts<SupersedeBillingDocument>>> ReadSupersedeAsync(HttpContext context) =>
        ReadAsync<SupersedeBillingDocument>(context, SupersedeCommandLimit);

    private static async Task<ErrorOr<UploadParts<TCommand>>> ReadAsync<TCommand>(HttpContext context, int commandLimit)
        where TCommand : class
    {
        var requestLimit = ContentLimit + commandLimit + OverheadLimit;
        if (context.Request.ContentLength > requestLimit)
        {
            return Errors.BillingDocument.TooLarge;
        }

        if (!MediaTypeHeaderValue.TryParse(context.Request.ContentType, out var media)
            || !media.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            return Errors.BillingDocument.MediaTypeUnsupported;
        }

        var boundary = HeaderUtilities.RemoveQuotes(media.Boundary);
        if (boundary.Length is < 1 or > 70 || boundary.Value!.Any(c => c < ' ' || c > '~'))
        {
            return Errors.BillingDocument.Invalid;
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = requestLimit;
        }

        try
        {
            var reader = new MultipartReader(boundary.Value!, context.Request.Body) { HeadersCountLimit = 8, HeadersLengthLimit = 4096 };
            return await ReadPartsAsync<TCommand>(reader, commandLimit, context.RequestAborted);
        }
        catch (BadHttpRequestException error) when (error.StatusCode == 413)
        {
            return Errors.BillingDocument.TooLarge;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException)
        {
            context.RequestAborted.ThrowIfCancellationRequested();
            return Errors.BillingDocument.Invalid;
        }
    }

    private static async Task<ErrorOr<UploadParts<TCommand>>> ReadPartsAsync<TCommand>(MultipartReader reader,
        int commandLimit, CancellationToken ct) where TCommand : class
    {
        var metadata = await reader.ReadNextSectionAsync(ct);
        if (Disposition(metadata, "command") is null || !HasMediaType(metadata!, "application/json"))
        {
            return Errors.BillingDocument.Invalid;
        }

        var json = await ReadBoundedAsync(metadata!.Body, commandLimit, ct);
        var command = json is null ? null : JsonSerializer.Deserialize<TCommand>(json, Strict);
        if (command is null)
        {
            return Errors.BillingDocument.Invalid;
        }

        var file = await reader.ReadNextSectionAsync(ct);
        var disposition = Disposition(file, "content");
        if (disposition is null)
        {
            return Errors.BillingDocument.Invalid;
        }

        if (!HasMediaType(file!, BillingDocumentMetadataValidator.PdfMediaType))
        {
            return Errors.BillingDocument.MediaTypeUnsupported;
        }

        var bytes = await ReadBoundedAsync(file!.Body, ContentLimit, ct);
        if (bytes is null)
        {
            return Errors.BillingDocument.TooLarge;
        }

        if (await reader.ReadNextSectionAsync(ct) is not null)
        {
            return Errors.BillingDocument.Invalid;
        }

        var name = disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName;
        return new UploadParts<TCommand>(command, HeaderUtilities.RemoveQuotes(name).Value, bytes);
    }

    private static ContentDispositionHeaderValue? Disposition(MultipartSection? part, string name) =>
        ContentDispositionHeaderValue.TryParse(part?.ContentDisposition, out var disposition)
        && disposition.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase)
        && HeaderUtilities.RemoveQuotes(disposition.Name).Equals(name, StringComparison.Ordinal)
            ? disposition : null;

    private static bool HasMediaType(MultipartSection part, string mime) =>
        MediaTypeHeaderValue.TryParse(part.ContentType, out var media) && media.MediaType.Equals(mime, StringComparison.OrdinalIgnoreCase);

    private static async Task<byte[]?> ReadBoundedAsync(Stream stream, int limit, CancellationToken ct)
    {
        using var body = new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            while (true)
            {
                var remaining = limit - (int)body.Length;
                var read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining + 1)), ct);
                if (read == 0)
                {
                    return body.ToArray();
                }

                if (read > remaining)
                {
                    return null;
                }

                body.Write(buffer, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}
