namespace Intelibill.Infrastructure.Data.Records;

internal sealed class CapacityReservationReceiptRecord
{
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public Guid OrderId { get; set; }
    public Guid EventId { get; set; }
    public string Phase { get; set; } = null!;
    public long Revision { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string Digest { get; set; } = null!;
    public string? FenceHash { get; set; }
    public string Outcome { get; set; } = null!;
    public byte[] Command { get; set; } = null!;
    public string Assertion { get; set; } = null!;
    public string PublicKey { get; set; } = null!;
}
