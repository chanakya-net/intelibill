namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingOwnershipAcceptanceRecord
{
    public Guid TransferId { get; set; }
    public Guid AccountId { get; set; }
    public Guid RecipientActorId { get; set; }
    public Guid RecipientMemberId { get; set; }
    public int RecipientBeforeRevision { get; set; }
    public int RecipientAfterRevision { get; set; }
    public int OwnerAfterRevision { get; set; }
    public Guid OperationKey { get; set; }
    public Guid RequestId { get; set; }
    public byte[] RequestHash { get; set; } = null!;
    public DateTimeOffset EffectiveAt { get; set; }
}
