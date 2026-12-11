namespace Intelibill.Infrastructure.Data.Records;

internal sealed class CoverageSlotActivationRecord
{
    public Guid AssignmentId { get; set; }
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public Guid EventId { get; set; }
    public DateTimeOffset ActivatedAt { get; set; }
}
