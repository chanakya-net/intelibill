namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class SubscriptionCancellationReceiptRecord
{
    public Guid ChangeId { get; set; }
    public Guid AccountId { get; set; }
    public Guid OperationKey { get; set; }
    public Guid ActorId { get; set; }
    public int MembershipRevision { get; set; }
    public Guid RequestId { get; set; }
    public string PayloadHash { get; set; } = null!;
    public string SourceHash { get; set; } = null!;
}
