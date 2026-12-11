namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class ActiveOperationalClosureTargetsView
{
    public Guid? ClosureId { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? AffiliationRequestId { get; set; }
    public string? ShopName { get; set; }
    public Guid? ConsentId { get; set; }
    public string? WorkDigest { get; set; }
    public Guid? EventId { get; set; }
}
