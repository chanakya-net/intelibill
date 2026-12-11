namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaidSlotHandoffRecord
{
    public Guid HandoffId { get; set; }
    public Guid ExceptionId { get; set; }
    public Guid ApprovalId { get; set; }
    public long Generation { get; set; }
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public Guid? SlotOriginShopId { get; set; }
    public int SlotGeneration { get; set; }
    public Guid OutgoingShopId { get; set; }
    public Guid OutgoingAffiliationId { get; set; }
    public Guid IncomingShopId { get; set; }
    public Guid IncomingAffiliationId { get; set; }
    public DateTimeOffset? PreviousStartsAt { get; set; }
    public DateTimeOffset CutoverAt { get; set; }
    public DateTimeOffset OriginalEndsAt { get; set; }
    public Guid? CourtesyGrantId { get; set; }
    public Guid? CourtesyTermId { get; set; }
    public DateTimeOffset? CourtesyStartsAt { get; set; }
    public Guid ConsumeReceiptEvent { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
