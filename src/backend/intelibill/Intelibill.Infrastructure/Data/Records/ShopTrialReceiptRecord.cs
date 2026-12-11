namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopTrialReceiptRecord
{
    public Guid EventId { get; set; }
    public Guid ShopId { get; set; }
    public string Status { get; set; } = null!;
    public string? Reason { get; set; }
}
