namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ReopeningOwnerConsentRecord
{
    public Guid ClosureId { get; set; }
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public Guid AffiliationId { get; set; }
    public Guid MembershipId { get; set; }
    public long OwnerVersion { get; set; }
    public Guid ActorId { get; set; }
    public Guid OperationKey { get; set; }
    public string DisplayName { get; set; } = null!;
    public DateTimeOffset ConsentedAt { get; set; }
    public string BusinessReference { get; set; } = null!;
}
