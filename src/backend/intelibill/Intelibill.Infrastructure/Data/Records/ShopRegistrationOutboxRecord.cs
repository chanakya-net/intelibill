namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopRegistrationOutboxRecord
{
    public Guid EventId { get; set; }
    public Guid ShopId { get; set; }
    public long Revision { get; set; }
    public byte[] Payload { get; set; } = null!;
    public string Digest { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset DueAt { get; set; }
    public Guid? Lease { get; set; }
    public int Attempts { get; set; }
    public string State { get; set; } = "Pending";
}
