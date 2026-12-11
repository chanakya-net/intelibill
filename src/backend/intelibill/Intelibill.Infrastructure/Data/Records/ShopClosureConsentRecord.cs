namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopClosureConsentRecord
{
    public Guid Id { get; set; }
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public Guid AffiliationId { get; set; }
    public Guid ProposalId { get; set; }
    public bool IsAccountClosure { get; set; }
    public Guid OperationKey { get; set; }
    public Guid ActorId { get; set; }
    public Guid MembershipId { get; set; }
    public long OwnerVersion { get; set; }
    public long ClosureVersion { get; set; }
    public string ScopeDigest { get; set; } = null!;
    public string WorkDigest { get; set; } = null!;
    public string Evidence { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
