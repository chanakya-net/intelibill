namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class NotificationEmailEventRecord
{
    public Guid Id { get; set; }
    public Guid DeliveryId { get; set; }
    public Guid AccountId { get; set; }
    public int Attempt { get; set; }
    public string State { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
