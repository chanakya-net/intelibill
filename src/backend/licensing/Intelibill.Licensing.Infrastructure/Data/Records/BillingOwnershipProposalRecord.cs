namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingOwnershipProposalRecord
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string AccountName { get; set; } = null!;
    public Guid OwnerActorId { get; set; }
    public Guid OwnerMemberId { get; set; }
    public int OwnerRevision { get; set; }
    public Guid? RecipientActorId { get; set; }
    public string? RecipientMemberships { get; set; }
    public Guid OperationKey { get; set; }
    public Guid RequestId { get; set; }
    public byte[] RequestHash { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public string ResponsibilityPolicyVersion { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
