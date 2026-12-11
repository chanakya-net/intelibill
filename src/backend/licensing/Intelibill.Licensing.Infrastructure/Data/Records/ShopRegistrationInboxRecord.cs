namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopRegistrationInboxRecord
{
    public Guid EventId { get; set; }
    public Guid ShopId { get; set; }
    public long Revision { get; set; }
    public string Digest { get; set; } = null!;
}
