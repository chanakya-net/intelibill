namespace Intelibill.Infrastructure.Data.Records;

internal sealed class MerchantCoverageExceptionActivationRecord
{
    public Guid ExceptionId { get; set; }
    public string Leg { get; set; } = null!;
    public long Generation { get; set; }
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public Guid EventId { get; set; }
    public long ShopRevision { get; set; }
    public DateTimeOffset ActivatedAt { get; set; }
}
