namespace Intelibill.Infrastructure.Data.Records;

internal sealed class CoverageTransferConsentEventRecord
{
    public Guid Id { get; set; }
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public Guid DestinationAccountId { get; set; }
    public Guid TransferId { get; set; }
    public long ProposalRevision { get; set; }
    public string TermsDigest { get; set; } = null!;
    public Guid AffiliationRequestId { get; set; }
    public Guid ActorId { get; set; }
    public Guid MembershipId { get; set; }
    public long AuthorityVersion { get; set; }
    public Guid OperationKey { get; set; }
    public string RequestHash { get; set; } = null!;
    public int Generation { get; set; }
    public string Kind { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
