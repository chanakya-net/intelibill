namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageSlotAssignmentDeliveryRecord
{
    public Guid AssignmentId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public Guid EventId { get; set; }
}
