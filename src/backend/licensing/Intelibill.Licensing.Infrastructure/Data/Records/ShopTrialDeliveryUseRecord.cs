namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopTrialDeliveryUseRecord
{
    public Guid ReplayId { get; set; }
    public Guid EventId { get; set; }
    public Guid ShopId { get; set; }
    public string Digest { get; set; } = null!;
    public DateTimeOffset ExpiresAt { get; set; }
}
