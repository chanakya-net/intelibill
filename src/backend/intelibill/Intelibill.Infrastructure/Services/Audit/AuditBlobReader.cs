using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Azure;
using Azure.Storage.Blobs;
using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Audit;

internal sealed class AuditBlobReader : IAuditBlobReader
{
    private readonly BlobContainerClient _containerClient;

    public AuditBlobReader(IOptions<AuditOptions> options)
        : this(CreateContainerClient(options.Value))
    {
    }

    internal AuditBlobReader(BlobContainerClient containerClient)
    {
        _containerClient = containerClient;
    }

    public async IAsyncEnumerable<string> ReadDayLinesAsync(
        Guid shopId,
        DateOnly utcDay,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var blobPath = AuditBlobFormat.BlobPath(shopId, utcDay);
        var blobClient = _containerClient.GetBlobClient(blobPath);

        Stream? blobStream;
        try
        {
            blobStream = await blobClient.OpenReadAsync(cancellationToken: cancellationToken);
        }
        catch (RequestFailedException ex) when (IsBlobOrContainerNotFound(ex))
        {
            yield break;
        }

        await using var ownedStream = blobStream;
        await using var gzip = new GZipStream(ownedStream, CompressionMode.Decompress, leaveOpen: false);
        using var reader = new StreamReader(gzip, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length > 0)
            {
                yield return line;
            }
        }
    }

    public async Task<IReadOnlyList<Guid>> ListShopsForDayAsync(
        DateOnly utcDay,
        CancellationToken cancellationToken = default)
    {
        var expectedSuffix = string.Create(
            CultureInfo.InvariantCulture,
            $"/{utcDay.Year:D4}/{utcDay.Month:D2}/{utcDay.Day:D2}.ndjson.gz");

        var shops = new HashSet<Guid>();
        try
        {
            await foreach (var blob in _containerClient.GetBlobsAsync(cancellationToken: cancellationToken))
            {
                if (TryExtractShopIdForDay(blob.Name, expectedSuffix, out var shopId))
                {
                    shops.Add(shopId);
                }
            }
        }
        catch (RequestFailedException ex) when (IsBlobOrContainerNotFound(ex))
        {
            return [];
        }

        return shops.OrderBy(id => id).ToArray();
    }

    internal static bool TryExtractShopIdForDay(string blobName, string expectedSuffix, out Guid shopId)
    {
        shopId = Guid.Empty;
        if (!blobName.EndsWith(expectedSuffix, StringComparison.Ordinal))
        {
            return false;
        }

        var prefixLength = blobName.Length - expectedSuffix.Length;
        return prefixLength == 32
            && Guid.TryParseExact(blobName.AsSpan(0, prefixLength), "N", out shopId);
    }

    private static bool IsBlobOrContainerNotFound(RequestFailedException ex) =>
        ex.Status == 404
        || string.Equals(ex.ErrorCode, "BlobNotFound", StringComparison.OrdinalIgnoreCase)
        || string.Equals(ex.ErrorCode, "ContainerNotFound", StringComparison.OrdinalIgnoreCase);

    private static BlobContainerClient CreateContainerClient(AuditOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            var emulatorClient = new BlobServiceClient(options.ConnectionString);
            return emulatorClient.GetBlobContainerClient(options.ContainerName);
        }

        if (string.IsNullOrWhiteSpace(options.BlobServiceUri))
        {
            throw new InvalidOperationException("Audit:BlobServiceUri must be configured for Azure audit archive reads.");
        }

        var credential = AzureCredentials.Create(options.ManagedIdentityClientId);
        var serviceClient = new BlobServiceClient(new Uri(options.BlobServiceUri), credential);
        return serviceClient.GetBlobContainerClient(options.ContainerName);
    }
}

internal sealed class DisabledAuditBlobReader : IAuditBlobReader
{
    public async IAsyncEnumerable<string> ReadDayLinesAsync(
        Guid shopId,
        DateOnly utcDay,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield break;
    }

    public Task<IReadOnlyList<Guid>> ListShopsForDayAsync(
        DateOnly utcDay,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Guid>>([]);
}
