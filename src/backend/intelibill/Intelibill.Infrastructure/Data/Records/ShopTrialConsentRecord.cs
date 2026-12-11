namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopTrialConsentRecord
{
    public Guid EventId { get; set; }
    public Guid ShopId { get; set; }
    public Guid ActorId { get; set; }
    public Guid MembershipId { get; set; }
    public long AuthorityVersion { get; set; }
    public Guid OperationKey { get; set; }
    public DateTimeOffset AcceptedAt { get; set; }
    public int ActiveMembers { get; set; }
    public string Payload { get; set; } = null!;
}
