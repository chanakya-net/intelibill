namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class EntitlementShopHeadRecord
{
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public long Revision { get; set; }
    public DateTimeOffset NextVerificationAt { get; set; }
}
