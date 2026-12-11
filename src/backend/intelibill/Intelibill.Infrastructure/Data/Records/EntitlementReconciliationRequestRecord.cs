namespace Intelibill.Infrastructure.Data.Records;

internal sealed class EntitlementReconciliationRequestRecord
{
    public Guid ShopId { get; set; }
    public Guid EventId { get; set; }
    public DateTimeOffset NextCheckAt { get; set; }
    public DateTimeOffset LastQueuedAt { get; set; }
}
