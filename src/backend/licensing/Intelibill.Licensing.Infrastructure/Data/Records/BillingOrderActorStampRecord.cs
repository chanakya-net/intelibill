namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingOrderActorStampRecord
{
    public Guid AccountId { get; set; }
    public Guid ActorId { get; set; }
    public Guid Stamp { get; set; }
}
