namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopAffiliationConsentEventRecord
{
    public Guid Id { get; set; }
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public Guid RequestId { get; set; }
    public Guid ActorId { get; set; }
    public Guid MembershipId { get; set; }
    public long AuthorityVersion { get; set; }
    public Guid OperationKey { get; set; }
    public string Kind { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
    public Guid? TermId { get; set; }
    public string ShopName { get; set; } = null!;
    public string OwnerName { get; set; } = null!;
    public DateTimeOffset RequestExpiresAt { get; set; }
}
