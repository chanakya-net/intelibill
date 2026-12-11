namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalRestrictionReleaseDeliveryRecord
{
    public Guid ReleaseId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public Guid EventId { get; set; }
}
