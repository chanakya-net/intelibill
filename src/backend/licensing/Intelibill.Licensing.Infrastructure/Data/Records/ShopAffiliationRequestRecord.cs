namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopAffiliationRequestRecord
{
    public Guid RequestId { get; set; }
    public Guid AccountId { get; set; }
    public string AccountName { get; set; } = null!;
    public Guid ShopId { get; set; }
    public Guid RequesterId { get; set; }
    public int RequesterRevision { get; set; }
    public Guid OperationKey { get; set; }
    public Guid? TermId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ReviewedRefundPaidThrough { get; set; }
}
