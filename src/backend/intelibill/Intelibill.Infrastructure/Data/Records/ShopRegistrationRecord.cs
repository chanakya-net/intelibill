namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopRegistrationRecord
{
    public Guid ShopId { get; set; }
    public string ShopReference { get; set; } = null!;
    public long Revision { get; set; }
    public long AckRevision { get; set; }
}
