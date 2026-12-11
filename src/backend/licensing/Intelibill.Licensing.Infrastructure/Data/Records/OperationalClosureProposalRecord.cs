namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalClosureProposalRecord
{
    public Guid Id { get; set; }
    public long Ordinal { get; set; }
    public Guid AccountId { get; set; }
    public Guid ActorId { get; set; }
    public int BillingRevision { get; set; }
    public string FinancialTreatment { get; set; } = null!;
    public string ScopeDigest { get; set; } = null!;
    public string Scope { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public Guid? OperationKey { get; set; }
}
