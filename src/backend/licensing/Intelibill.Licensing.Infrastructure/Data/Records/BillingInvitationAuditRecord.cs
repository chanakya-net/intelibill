namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingInvitationAuditRecord
{
    public Guid InvitationId { get; set; }
    public Guid AccountId { get; set; }
    public int Version { get; set; } = 1;
    public Guid ActorId { get; set; }
    public Guid RequestId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string Action { get; set; } = null!;
    public int InvitationRevision { get; set; }
    public Guid? MemberId { get; set; }
}
