using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Documents;

public record BillingDocumentMetadata
{
    public string Kind { get; init; } = "";
    public string FileName { get; init; } = "";
    public string MediaType { get; init; } = "";
    public int ByteLength { get; init; }
    public string Sha256 { get; init; } = "";
    public string IssuerName { get; init; } = "";
    public string IssuerReference { get; init; } = "";
    public DateOnly IssuedOn { get; init; }

    public override string ToString() => "[REDACTED]";
}

public sealed record UploadBillingDocument : BillingDocumentMetadata
{
    public Guid OperationKey { get; init; }
    public string PreviewDigest { get; init; } = "";
    public bool Confirmed { get; init; }

    public override string ToString() => "[REDACTED]";
}

public record SupersedeBillingDocumentMetadata : BillingDocumentMetadata
{
    public string Reason { get; init; } = "";

    public override string ToString() => "[REDACTED]";
}

public sealed record SupersedeBillingDocument : SupersedeBillingDocumentMetadata
{
    public Guid OperationKey { get; init; }
    public string PreviewDigest { get; init; } = "";
    public bool Confirmed { get; init; }

    public override string ToString() => "[REDACTED]";
}

public sealed record BillingDocumentOrder(string PlanName, string Period, long AmountPaise, string Currency,
    DateTimeOffset AcceptedAt, int Revision, string SnapshotHash);

public sealed record BillingDocumentList(Guid AccountId, Guid OrderId, BillingDocumentOrder Order,
    int PaymentConfirmations, BillingDocumentVersionView[] Documents)
{
    public int SchemaVersion { get; } = 1;
    public override string ToString() => "[REDACTED]";
}

public sealed record BillingDocumentPreview(Guid AccountId, Guid OrderId, BillingDocumentOrder Order,
    int PaymentConfirmations, BillingDocumentMetadata Metadata, string PreviewDigest)
{
    public int SchemaVersion { get; } = 1;
    public int Version { get; } = 1;
    public override string ToString() => "[REDACTED]";
}

public sealed record BillingDocumentSupersessionPreview(Guid AccountId, Guid OrderId, BillingDocumentOrder Order,
    int PaymentConfirmations, Guid DocumentId, Guid SupersedesVersionId, int SupersedesVersion, int Version,
    BillingDocumentMetadata Metadata, string Reason, string PreviewDigest)
{
    public int SchemaVersion { get; } = 1;
    public override string ToString() => "[REDACTED]";
}

public sealed record BillingDocumentVersionView(Guid AccountId, Guid OrderId, Guid DocumentId, Guid VersionId,
    int Version, Guid? SupersedesVersionId, string Kind, string FileName, string MediaType, int ByteLength,
    string Sha256, string IssuerName, string IssuerReference, DateOnly IssuedOn, Guid OperationKey,
    Guid UploadedBy, DateTimeOffset MfaVerifiedAt, DateTimeOffset UploadedAt, string? SupersessionReason = null)
{
    public int SchemaVersion { get; } = 1;
    public override string ToString() => "[REDACTED]";
}

public sealed record StoredBillingDocument(BillingDocumentVersionView View, string PayloadHash);
public sealed record StoredBillingDocumentContent(BillingDocumentVersionView View, byte[] Content)
{
    public override string ToString() => "[REDACTED]";
}
public sealed record BillingDocumentUpload(BillingDocumentVersionView Document, bool Created);

public interface IBillingDocumentStore
{
    Task<BillingDocumentVersionView[]> ListAsync(Guid account, Guid order, int? beforeVersion, int limit, CancellationToken ct);
    Task<BillingDocumentVersionView?> FindVersionAsync(Guid account, Guid order, Guid version, CancellationToken ct);
    Task<BillingDocumentVersionView?> FindLatestAsync(Guid account, Guid order, CancellationToken ct);
    Task<StoredBillingDocumentContent?> FindContentAsync(Guid account, Guid order, Guid version, CancellationToken ct);
    Task<StoredBillingDocument?> FindOperationAsync(Guid account, Guid key, CancellationToken ct);
    Task<int> CountConfirmationsAsync(Guid account, Guid order, CancellationToken ct);
    Task<bool> InsertAsync(StoredBillingDocument document, Guid session, byte[] content, CancellationToken ct);
}
