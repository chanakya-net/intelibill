namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalClosureTargetRecord
{
    public Guid ClosureId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public Guid AffiliationRequestId { get; set; }
    public string ShopName { get; set; } = null!;
    public Guid ConsentId { get; set; }
    public string WorkDigest { get; set; } = null!;
    public Guid EventId { get; set; }
}
