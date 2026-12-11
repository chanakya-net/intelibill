namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingActorChangeVersionRecord
{
    public Guid ActorId { get; set; }
    public Guid Stamp { get; set; }
}
