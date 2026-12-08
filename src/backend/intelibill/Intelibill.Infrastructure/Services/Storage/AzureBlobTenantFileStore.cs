using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Intelibill.Application.Common.Storage;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Storage;

internal sealed class AzureBlobTenantFileStore : ITenantFileStore
{
    private const string DefaultContentType = "application/octet-stream";

    private readonly BlobContainerClient _containerClient;

    public AzureBlobTenantFileStore(IOptions<FileStorageOptions> options)
        : this(CreateContainerClient(options.Value))
    {
    }

    internal AzureBlobTenantFileStore(BlobContainerClient containerClient)
    {
        _containerClient = containerClient;
    }

    public async Task<Stream> OpenWriteAsync(
        Guid shopId,
        string key,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        TenantFileKeys.Validate(shopId, key);
        var blobClient = _containerClient.GetBlobClient(key);
        var options = new BlobOpenWriteOptions
        {
            HttpHeaders = new BlobHttpHeaders
            {
                ContentType = NormalizeContentType(contentType),
            },
        };

        return await blobClient.OpenWriteAsync(overwrite: true, options, cancellationToken);
    }

    public async Task WriteAsync(
        Guid shopId,
        string key,
        Stream content,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        TenantFileKeys.Validate(shopId, key);
        var blobClient = _containerClient.GetBlobClient(key);
        var options = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders
            {
                ContentType = NormalizeContentType(contentType),
            },
        };

        await blobClient.UploadAsync(content, options, cancellationToken);
    }

    public async Task<TenantFileReadResult?> OpenReadAsync(
        Guid shopId,
        string key,
        CancellationToken cancellationToken = default)
    {
        TenantFileKeys.Validate(shopId, key);
        var blobClient = _containerClient.GetBlobClient(key);

        try
        {
            var response = await blobClient.DownloadStreamingAsync(cancellationToken: cancellationToken);
            var details = response.Value.Details;
            var contentType = NormalizeContentType(details.ContentType);
            return new TenantFileReadResult(response.Value.Content, contentType, details.ContentLength);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteAsync(
        Guid shopId,
        string key,
        CancellationToken cancellationToken = default)
    {
        TenantFileKeys.Validate(shopId, key);
        var blobClient = _containerClient.GetBlobClient(key);
        await blobClient.DeleteIfExistsAsync(
            DeleteSnapshotsOption.IncludeSnapshots,
            cancellationToken: cancellationToken);
    }

    private static BlobContainerClient CreateContainerClient(FileStorageOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.BlobServiceUri))
        {
            throw new InvalidOperationException("FileStorage:BlobServiceUri must be configured for AzureBlob.");
        }

        var credential = AzureCredentials.Create(options.ManagedIdentityClientId);
        var serviceClient = new BlobServiceClient(new Uri(options.BlobServiceUri), credential);
        return serviceClient.GetBlobContainerClient(options.ContainerName);
    }

    private static string NormalizeContentType(string? contentType) =>
        string.IsNullOrWhiteSpace(contentType) ? DefaultContentType : contentType.Trim();
}
