namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class GatewayInboxWorkRecord
{
    public Guid InboxId { get; set; }
    public string Status { get; set; } = "Pending";
    public string? Outcome { get; set; }
    public string? LastFailure { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? AttemptId { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}
