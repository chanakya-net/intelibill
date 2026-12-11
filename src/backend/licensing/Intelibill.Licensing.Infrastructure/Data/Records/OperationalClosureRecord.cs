namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalClosureRecord
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid ActorId { get; set; }
    public Guid? ShopId { get; set; }
    public Guid OperationKey { get; set; }
    public string RequestDigest { get; set; } = null!;
    public string FinancialTreatment { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
