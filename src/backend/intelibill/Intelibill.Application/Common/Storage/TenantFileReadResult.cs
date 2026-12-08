namespace Intelibill.Application.Common.Storage;

public sealed record TenantFileReadResult(Stream Content, string ContentType, long? SizeBytes) : IAsyncDisposable
{
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}
