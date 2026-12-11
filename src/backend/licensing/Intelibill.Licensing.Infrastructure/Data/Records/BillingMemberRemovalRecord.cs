namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingMemberRemovalRecord
{
    public int Version { get; set; } = 1;
    public Guid AccountId { get; set; }
    public Guid MemberId { get; set; }
    public Guid ActorId { get; set; }
    public int ActorRevision { get; set; }
    public Guid OperationKey { get; set; }
    public Guid RequestId { get; set; }
    public byte[] RequestHash { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public DateTimeOffset RemovedAt { get; set; }
    public int BeforeRole { get; set; } = 2;
    public int AfterRole { get; set; } = 2;
    public int BeforeStatus { get; set; } = 1;
    public int AfterStatus { get; set; } = 2;
    public int BeforeRevision { get; set; }
    public int AfterRevision { get; set; }
}
