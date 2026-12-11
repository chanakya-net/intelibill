namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingDocumentVersionRecord
{
    public Guid AccountId { get; set; }
    public Guid DocumentId { get; set; }
    public Guid VersionId { get; set; }
    public int VersionNumber { get; set; }
    public Guid? SupersedesVersionId { get; set; }
    public Guid OrderId { get; set; }
    public string Kind { get; set; } = null!;
    public string MediaType { get; set; } = null!;
    public string FileName { get; set; } = null!;
    public int ByteLength { get; set; }
    public string ContentSha256 { get; set; } = null!;
    public byte[] Content { get; set; } = null!;
    public string IssuerName { get; set; } = null!;
    public string IssuerReference { get; set; } = null!;
    public DateOnly IssuedOn { get; set; }
    public Guid OperationKey { get; set; }
    public string PayloadHash { get; set; } = null!;
    public Guid AdminId { get; set; }
    public Guid SessionId { get; set; }
    public DateTimeOffset MfaVerifiedAt { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
    public string? SupersessionReason { get; set; }
    public int? SupersedesVersionNumber { get; set; }
}
