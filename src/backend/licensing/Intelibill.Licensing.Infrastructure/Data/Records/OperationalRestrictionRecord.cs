namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalRestrictionRecord
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid? ShopId { get; set; }
    public long Version { get; set; }
    public string Mode { get; set; } = null!;
    public DateTimeOffset EffectiveAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string CustomerExplanation { get; set; } = null!;
    public string InternalReason { get; set; } = null!;
    public string ReviewReference { get; set; } = null!;
    public Guid ActorId { get; set; }
    public Guid SessionId { get; set; }
    public Guid OperationKey { get; set; }
    public string PayloadDigest { get; set; } = null!;
}
