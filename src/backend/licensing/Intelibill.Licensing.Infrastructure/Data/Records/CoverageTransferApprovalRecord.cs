namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageTransferApprovalRecord
{
    public Guid TransferId { get; set; }
    public Guid SourceAccountId { get; set; }
    public Guid DestinationAccountId { get; set; }
    public Guid ShopId { get; set; }
    public Guid AffiliationId { get; set; }
    public Guid SourceTermId { get; set; }
    public Guid AdminId { get; set; }
    public Guid SessionId { get; set; }
    public DateTimeOffset MfaVerifiedAt { get; set; }
    public Guid OperationKey { get; set; }
    public string Hash { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public string ReviewDigest { get; set; } = null!;
    public Guid[] Consents { get; set; } = null!;
    public DateTimeOffset CutoverAt { get; set; }
    public DateTimeOffset PaidThroughAt { get; set; }
    public Guid PrepareEvent { get; set; }
    public DateTimeOffset DecidedAt { get; set; }
}
