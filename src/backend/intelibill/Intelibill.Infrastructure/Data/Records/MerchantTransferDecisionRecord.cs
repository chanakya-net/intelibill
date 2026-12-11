namespace Intelibill.Infrastructure.Data.Records;

internal sealed class MerchantTransferDecisionRecord
{
    public Guid EventId { get; set; }
    public Guid TransferId { get; set; }
    public Guid ShopId { get; set; }
    public Guid SourceAccountId { get; set; }
    public Guid DestinationAccountId { get; set; }
    public Guid AffiliationId { get; set; }
    public DateTimeOffset CutoverAt { get; set; }
    public DateTimeOffset PaidThroughAt { get; set; }
    public string Phase { get; set; } = null!;
    public string Outcome { get; set; } = null!;
    public string Digest { get; set; } = null!;
    public byte[] Command { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
