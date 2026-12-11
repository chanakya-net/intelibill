namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CheckoutOrderAcceptanceRecord
{
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid ActorId { get; set; }
    public int MembershipRevision { get; set; }
    public Guid RequestId { get; set; }
    public Guid OperationKey { get; set; }
    public string RequestHash { get; set; } = null!;
    public Guid ReplayId { get; set; }
    public int QuoteRevision { get; set; }
    public string SnapshotHash { get; set; } = null!;
    public string CustomerTermsVersion { get; set; } = null!;
    public string RefundPolicyVersion { get; set; } = null!;
    public DateTimeOffset AcceptedAt { get; set; }
}
