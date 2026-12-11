namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ManualPaymentReceiptRecord
{
    public Guid ReceiptId { get; set; }
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid OperationKey { get; set; }
    public Guid AdminId { get; set; }
    public Guid SessionId { get; set; }
    public DateTimeOffset MfaVerifiedAt { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset VerifiedAt { get; set; }
    public long AmountPaise { get; set; }
    public string Currency { get; set; } = null!;
    public string ReceivingAccountId { get; set; } = null!;
    public string ConfigurationVersion { get; set; } = null!;
    public string EvidencePolicyVersion { get; set; } = null!;
    public string Environment { get; set; } = null!;
    public string ReferenceDigest { get; set; } = null!;
    public string ProtectedPayload { get; set; } = null!;
    public int QuoteRevision { get; set; }
    public string SnapshotHash { get; set; } = null!;
    public string? ReviewReason { get; set; }
    public Guid? TermId { get; set; }
    public string BusinessReference { get; set; } = null!;
}
