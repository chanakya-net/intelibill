namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageTransferProposalRecord
{
    public Guid TransferId { get; set; }
    public long ProposalRevision { get; set; }
    public Guid SourceAccountId { get; set; }
    public string SourceAccountName { get; set; } = null!;
    public Guid DestinationAccountId { get; set; }
    public Guid SourceTermId { get; set; }
    public Guid ShopId { get; set; }
    public string ShopName { get; set; } = null!;
    public Guid SourceAffiliationId { get; set; }
    public string Treatment { get; set; } = null!;
    public DateTimeOffset? CutoverAt { get; set; }
    public DateTimeOffset SourcePaidThroughAt { get; set; }
    public int ObservedPermitCount { get; set; }
    public DateTimeOffset? ObservedPermitDeadline { get; set; }
    public DateTimeOffset? LastContactAt { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
    public string PermitDigest { get; set; } = null!;
    public string EvidenceDigest { get; set; } = null!;
    public string TermsDigest { get; set; } = null!;
    public string RequestReason { get; set; } = null!;
    public Guid RequesterId { get; set; }
    public Guid RequesterMemberId { get; set; }
    public int RequesterRevision { get; set; }
    public Guid OperationKey { get; set; }
    public string RequestHash { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string State { get; set; } = null!;
    public string? RetiredReason { get; set; }
    public DateTimeOffset? RetiredAt { get; set; }
    public string? FundingDigest { get; set; }
}
