namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class NotificationChannelAdditionRecord
{
    public Guid JobId { get; set; }
    public Guid AccountId { get; set; }
    public string Channel { get; set; } = null!;
    public Guid RecipientUserId { get; set; }
    public int AuthorityRevision { get; set; }
    public byte[]? DestinationHash { get; set; }
    public string? ProtectedDestination { get; set; }
    public string? DestinationHint { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
