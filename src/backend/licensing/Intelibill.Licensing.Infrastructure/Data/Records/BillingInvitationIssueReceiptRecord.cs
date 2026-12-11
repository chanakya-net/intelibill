namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingInvitationIssueReceiptRecord
{
    public Guid AccountId { get; set; }
    public Guid ActorId { get; set; }
    public Guid OperationKey { get; set; }
    public byte[] RequestHash { get; set; } = null!;
}
