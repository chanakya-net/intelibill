namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalRestrictionDeliveryRecord
{
    public Guid RestrictionId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public string ShopName { get; set; } = null!;
    public Guid EventId { get; set; }
}
