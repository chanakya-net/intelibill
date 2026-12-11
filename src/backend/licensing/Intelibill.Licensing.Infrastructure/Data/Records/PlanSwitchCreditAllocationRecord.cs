namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PlanSwitchCreditAllocationRecord
{
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid ConfirmationId { get; set; }
    public long AmountPaise { get; set; }
}
