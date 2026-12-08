namespace Intelibill.Domain.Entities;

public sealed class TallyExportBatch
{
    public Guid Id { get; init; }
    public long Sequence { get; private set; }
    public Guid ShopId { get; init; }
    public string CompanyKey { get; init; } = "";
    public string Scope { get; init; } = "";
    public string Mode { get; init; } = "";
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public Guid RequestedBy { get; init; }
    public DateTimeOffset RequestedAt { get; init; }
    public string ContentSha256 { get; init; } = "";
    public int MasterCount { get; init; }
    public int VoucherCount { get; init; }
    public int AlterCount { get; init; }
    public int CancelCount { get; init; }
    public string FileName { get; init; } = "";
    public string ContentType { get; init; } = "";
    public byte[]? Content { get; private set; }
    public string? StorageKey { get; private set; }

    public void StoreContent(byte[] content) => Content = content;

    public void StoreInFileStore(string storageKey)
    {
        StorageKey = storageKey;
        Content = null;
    }

    public void ClearStoredFile()
    {
        StorageKey = null;
        Content = null;
    }
}
