namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundObservationRecord
{
    public long ObservationId { get; set; }
    public Guid ReservationId { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
    public string Outcome { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public string? RefundReference { get; set; }
}
