using System.Globalization;
using System.IO.Compression;
using System.Text;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Audit;

public static class AuditBlobFormat
{
    public const int MaxAppendBlockBytes = 4 * 1024 * 1024;

    public static string BlobPath(Guid shopId, DateOnly utcDay) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{shopId:N}/{utcDay.Year:D4}/{utcDay.Month:D2}/{utcDay.Day:D2}.ndjson.gz");

    public static string AccountBlobPath(Guid userId, DateOnly utcDay) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"accounts/{userId:N}/{utcDay.Year:D4}/{utcDay.Month:D2}/{utcDay.Day:D2}.ndjson.gz");

    /// <summary>
    /// Compresses NDJSON lines into one or more complete gzip members, each at most
    /// <paramref name="maxChunkBytes"/> bytes. Concatenated gzip members are valid gzip
    /// and stream back cleanly through <see cref="GZipStream"/>.
    /// </summary>
    public static IReadOnlyList<byte[]> CompressInGzipMembers(
        IReadOnlyList<string> payloads,
        int maxChunkBytes = MaxAppendBlockBytes)
    {
        ArgumentNullException.ThrowIfNull(payloads);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxChunkBytes);

        if (payloads.Count == 0)
        {
            return [];
        }

        var fullMember = CompressMember(payloads);
        if (fullMember.Length <= maxChunkBytes || payloads.Count == 1)
        {
            return [fullMember];
        }

        var chunks = new List<byte[]>();
        SplitAndCompress(payloads, 0, payloads.Count, maxChunkBytes, chunks);
        return chunks;
    }

    public static IReadOnlyList<string> DecompressGzipMembers(Stream compressedStream)
    {
        ArgumentNullException.ThrowIfNull(compressedStream);

        using var gzip = new GZipStream(compressedStream, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new StreamReader(gzip, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);

        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0)
            {
                lines.Add(line);
            }
        }

        return lines;
    }

    private static void SplitAndCompress(
        IReadOnlyList<string> payloads,
        int start,
        int count,
        int maxChunkBytes,
        List<byte[]> output)
    {
        var slice = Slice(payloads, start, count);
        var compressed = CompressMember(slice);
        if (compressed.Length <= maxChunkBytes || count == 1)
        {
            output.Add(compressed);
            return;
        }

        var mid = count / 2;
        SplitAndCompress(payloads, start, mid, maxChunkBytes, output);
        SplitAndCompress(payloads, start + mid, count - mid, maxChunkBytes, output);
    }

    private static byte[] CompressMember(IReadOnlyList<string> payloads)
    {
        using var memory = new MemoryStream();
        using (var gzip = new GZipStream(memory, CompressionLevel.Optimal, leaveOpen: true))
        {
            foreach (var payload in payloads)
            {
                var utf8 = Encoding.UTF8.GetBytes(payload);
                gzip.Write(utf8);
                gzip.WriteByte((byte)'\n');
            }
        }

        return memory.ToArray();
    }

    private static List<string> Slice(IReadOnlyList<string> payloads, int start, int count)
    {
        var result = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            result.Add(payloads[start + i]);
        }

        return result;
    }
}

internal sealed class AuditBlobArchive : IAuditArchive, IIdentityAuditArchive, IDisposable
{
    private const string NdjsonContentType = "application/x-ndjson";
    private const string GzipContentEncoding = "gzip";

    private readonly BlobContainerClient _containerClient;
    private readonly bool _createIfNotExists;
    private readonly SemaphoreSlim _containerInitLock = new(1, 1);
    private volatile bool _containerInitialized;

    public AuditBlobArchive(IOptions<AuditOptions> options)
        : this(CreateContainerClient(options.Value), options.Value.CreateIfNotExists)
    {
    }

    internal AuditBlobArchive(BlobContainerClient containerClient, bool createIfNotExists = false)
    {
        _containerClient = containerClient;
        _createIfNotExists = createIfNotExists;
    }

    public Task AppendAsync(
        Guid shopId,
        DateOnly utcDay,
        IReadOnlyList<AuditOutboxItem> events,
        CancellationToken cancellationToken = default) =>
        AppendPayloadsAsync(
            AuditBlobFormat.BlobPath(shopId, utcDay),
            events.Select(e => e.Payload).ToArray(),
            cancellationToken);

    public Task AppendAccountAsync(
        Guid userId,
        DateOnly utcDay,
        IReadOnlyList<IdentityAuditOutboxItem> events,
        CancellationToken cancellationToken = default) =>
        AppendPayloadsAsync(
            AuditBlobFormat.AccountBlobPath(userId, utcDay),
            events.Select(e => e.Payload).ToArray(),
            cancellationToken);

    private async Task AppendPayloadsAsync(
        string blobName,
        string[] payloads,
        CancellationToken cancellationToken)
    {
        if (payloads.Length == 0)
        {
            return;
        }

        await EnsureContainerAsync(cancellationToken);

        var appendBlob = _containerClient.GetAppendBlobClient(blobName);
        var chunks = AuditBlobFormat.CompressInGzipMembers(payloads);

        foreach (var chunk in chunks)
        {
            await AppendChunkWithCreateFallbackAsync(appendBlob, chunk, cancellationToken);
        }
    }

    public void Dispose() => _containerInitLock.Dispose();

    private static async Task AppendChunkWithCreateFallbackAsync(
        AppendBlobClient appendBlob,
        byte[] chunk,
        CancellationToken cancellationToken)
    {
        try
        {
            await AppendBlockOnceAsync(appendBlob, chunk, cancellationToken);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            await CreateBlobIfAbsentAsync(appendBlob, cancellationToken);
            await AppendBlockOnceAsync(appendBlob, chunk, cancellationToken);
        }
    }

    private static async Task CreateBlobIfAbsentAsync(
        AppendBlobClient appendBlob,
        CancellationToken cancellationToken)
    {
        // Uses If-None-Match: * so only new blob creation runs (allowed by blobs/add/action without blobs/write).
        var options = new AppendBlobCreateOptions
        {
            HttpHeaders = new BlobHttpHeaders
            {
                ContentType = NdjsonContentType,
                ContentEncoding = GzipContentEncoding,
            },
        };

        await appendBlob.CreateIfNotExistsAsync(options, cancellationToken);
    }

    private static async Task AppendBlockOnceAsync(
        AppendBlobClient appendBlob,
        byte[] chunk,
        CancellationToken cancellationToken)
    {
        await using var stream = new MemoryStream(chunk, writable: false);
        await appendBlob.AppendBlockAsync(stream, cancellationToken: cancellationToken);
    }

    private async Task EnsureContainerAsync(CancellationToken cancellationToken)
    {
        if (!_createIfNotExists || _containerInitialized)
        {
            return;
        }

        await _containerInitLock.WaitAsync(cancellationToken);
        try
        {
            if (_containerInitialized)
            {
                return;
            }

            await _containerClient.CreateIfNotExistsAsync(
                PublicAccessType.None,
                cancellationToken: cancellationToken);
            _containerInitialized = true;
        }
        finally
        {
            _containerInitLock.Release();
        }
    }

    private static BlobContainerClient CreateContainerClient(AuditOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            var emulatorClient = new BlobServiceClient(options.ConnectionString);
            return emulatorClient.GetBlobContainerClient(options.ContainerName);
        }

        if (string.IsNullOrWhiteSpace(options.BlobServiceUri))
        {
            throw new InvalidOperationException("Audit:BlobServiceUri must be configured for Azure audit archive.");
        }

        var credential = AzureCredentials.Create(options.ManagedIdentityClientId);
        var serviceClient = new BlobServiceClient(new Uri(options.BlobServiceUri), credential);
        return serviceClient.GetBlobContainerClient(options.ContainerName);
    }
}
