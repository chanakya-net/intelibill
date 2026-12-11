namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundApplicationRecord
{
    public Guid AccountId { get; set; }
    public Guid DecisionId { get; set; }
    public string Disposition { get; set; } = null!;
    public DateTimeOffset ObservedAt { get; set; }
}
