namespace Intelibill.Application.Common.Storage;

public interface ITenantFileStore
{
    Task<Stream> OpenWriteAsync(
        Guid shopId,
        string key,
        string contentType,
        CancellationToken cancellationToken = default);

    Task WriteAsync(
        Guid shopId,
        string key,
        Stream content,
        string contentType,
        CancellationToken cancellationToken = default);

    Task<TenantFileReadResult?> OpenReadAsync(
        Guid shopId,
        string key,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        Guid shopId,
        string key,
        CancellationToken cancellationToken = default);
}
