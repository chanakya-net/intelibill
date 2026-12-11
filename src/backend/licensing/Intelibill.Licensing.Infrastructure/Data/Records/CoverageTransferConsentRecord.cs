namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageTransferConsentRecord
{
    public Guid EventId { get; set; }
    public Guid TransferId { get; set; }
    public Guid SourceAccountId { get; set; }
    public Guid DestinationAccountId { get; set; }
    public string Purpose { get; set; } = null!;
    public int Generation { get; set; }
    public string Kind { get; set; } = null!;
    public Guid AccountId { get; set; }
    public string? AccountName { get; set; }
    public Guid ActorId { get; set; }
    public Guid MemberId { get; set; }
    public long AuthorityRevision { get; set; }
    public long ProposalRevision { get; set; }
    public string TermsDigest { get; set; } = null!;
    public Guid? OperationKey { get; set; }
    public string? RequestHash { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
