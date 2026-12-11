namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PendingPaymentAttemptRecord
{
    public Guid AttemptId { get; set; }
    public Guid AccountId { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public int Attempts { get; set; }
    public bool Completed { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
}
