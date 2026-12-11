namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentAttemptSessionRecord
{
    public Guid AttemptId { get; set; }
    public Guid AccountId { get; set; }
    public string ProviderOrderReference { get; set; } = null!;
    public string LauncherFlow { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
