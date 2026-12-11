namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class PendingShopAffiliationDecisionsResult
{
    public Guid? EventId { get; set; }
    public Guid? RequestId { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? TermId { get; set; }
    public Guid? ActorId { get; set; }
    public Guid? MembershipId { get; set; }
    public long? AuthorityVersion { get; set; }
    public string? ShopName { get; set; }
    public string? OwnerName { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
}
