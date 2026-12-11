namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ServiceRestorationAdjustmentRecord
{
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid GrantId { get; set; }
    public Guid? PaidTermId { get; set; }
}
