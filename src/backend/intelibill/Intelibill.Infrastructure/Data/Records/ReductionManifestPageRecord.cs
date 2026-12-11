namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ReductionManifestPageRecord
{
    public Guid AccountId { get; set; }
    public Guid ScheduleId { get; set; }
    public long Generation { get; set; }
    public int PageIndex { get; set; }
    public int PageCount { get; set; }
    public Guid EventId { get; set; }
    public Guid OrderId { get; set; }
    public Guid TermId { get; set; }
    public int TotalSourceShops { get; set; }
    public int RetainedShopCount { get; set; }
    public string SourceBindingDigest { get; set; } = null!;
    public string RetainedBindingDigest { get; set; } = null!;
    public DateTimeOffset ExpiresAt { get; set; }
    public string Digest { get; set; } = null!;
    public byte[] Payload { get; set; } = null!;
    public string Assertion { get; set; } = null!;
    public string PublicKey { get; set; } = null!;
}
