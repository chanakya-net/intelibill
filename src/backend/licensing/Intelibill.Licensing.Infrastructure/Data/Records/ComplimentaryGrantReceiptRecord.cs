namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ComplimentaryGrantReceiptRecord
{
    public Guid GrantId { get; set; }
    public Guid AccountId { get; set; }
    public Guid OperationKey { get; set; }
    public Guid AdminId { get; set; }
    public Guid SessionId { get; set; }
    public string Reason { get; set; } = null!;
    public string PayloadDigest { get; set; } = null!;
    public string SourceHash { get; set; } = null!;
    public long ExpectedVersion { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public Guid? PaymentOrderId { get; set; }
}
