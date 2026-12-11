namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentReviewDecisionRecord
{
    public Guid AccountId { get; set; }
    public Guid CaseId { get; set; }
    public Guid OperationKey { get; set; }
    public Guid AdminId { get; set; }
    public Guid SessionId { get; set; }
    public string Action { get; set; } = null!;
    public string Disposition { get; set; } = null!;
    public DateTimeOffset MfaVerifiedAt { get; set; }
    public DateTimeOffset DecidedAt { get; set; }
    public string ProtectedPayload { get; set; } = null!;
    public Guid? TermId { get; set; }
    public string? AcceptedSourceHash { get; set; }
    public string? ReviewedSourceHash { get; set; }
    public string? RecoveryPolicy { get; set; }
}
