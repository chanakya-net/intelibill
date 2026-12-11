namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopAffiliationRecord
{
    public Guid RequestId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public Guid? TermId { get; set; }
    public Guid EventId { get; set; }
    public Guid ActorId { get; set; }
    public Guid MembershipId { get; set; }
    public long AuthorityVersion { get; set; }
    public string ShopName { get; set; } = null!;
    public string OwnerName { get; set; } = null!;
    public DateTimeOffset AcceptedAt { get; set; }
    public DateTimeOffset AppliedAt { get; set; }
    public DateTimeOffset? CoverageEndsAt { get; set; }
}
