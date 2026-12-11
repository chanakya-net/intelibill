namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopRegistrationConflictRecord
{
    public Guid EventId { get; set; }
    public Guid ShopId { get; set; }
    public long Revision { get; set; }
    public string Digest { get; set; } = null!;
    public DateTimeOffset ReceivedAt { get; set; }
}
