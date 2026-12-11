namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class ActiveOperationalRestrictionsView
{
    public Guid? Id { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? ShopId { get; set; }
    public long? Version { get; set; }
    public string? Mode { get; set; }
    public DateTimeOffset? EffectiveAt { get; set; }
    public DateTimeOffset? RecordedAt { get; set; }
    public string? CustomerExplanation { get; set; }
    public string? InternalReason { get; set; }
    public string? ReviewReference { get; set; }
    public Guid? ActorId { get; set; }
    public Guid? SessionId { get; set; }
    public Guid? OperationKey { get; set; }
    public string? PayloadDigest { get; set; }
}
