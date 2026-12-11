namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingAccountInvitationRecord
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid InvitedActorId { get; set; }
    public Guid IssuerActorId { get; set; }
    public int IssuerRevision { get; set; }
    public string AccountName { get; set; } = null!;
    public byte[] ProofHash { get; set; } = null!;
    public string? SealedProof { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public int Revision { get; set; } = 1;
    public DateTimeOffset? AcceptedAt { get; set; }
    public Guid? AcceptedMemberId { get; set; }
}
