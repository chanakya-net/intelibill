namespace Intelibill.Infrastructure.Data.Records;

internal sealed class EntitlementOutboxRecord
{
    public Guid EventId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTimeOffset NextAttemptAt { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public int Attempts { get; set; }
    public string? LastFailure { get; set; }
    public DateTimeOffset? AckConfirmedAt { get; set; }
}
