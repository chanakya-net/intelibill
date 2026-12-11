namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingChangeVersionRecord
{
    public Guid AccountId { get; set; }
    public bool OwnerOnly { get; set; }
    public Guid Stamp { get; set; }
}
