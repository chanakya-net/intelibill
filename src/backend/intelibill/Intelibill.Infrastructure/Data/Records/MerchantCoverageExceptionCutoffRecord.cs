namespace Intelibill.Infrastructure.Data.Records;

internal sealed class MerchantCoverageExceptionCutoffRecord
{
    public Guid ExceptionId { get; set; }
    public long Generation { get; set; }
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public Guid ShopId { get; set; }
    public Guid AffiliationRequestId { get; set; }
    public DateTimeOffset CutoffAt { get; set; }
    public Guid DecisionEventId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
