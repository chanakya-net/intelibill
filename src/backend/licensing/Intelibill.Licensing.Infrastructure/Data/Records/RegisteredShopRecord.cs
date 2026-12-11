namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RegisteredShopRecord
{
    public Guid ShopId { get; set; }
    public string ShopReference { get; set; } = null!;
    public long Revision { get; set; }
    public string Name { get; set; } = null!;
    public string City { get; set; } = null!;
    public string? NormalizedName { get; set; }
}
