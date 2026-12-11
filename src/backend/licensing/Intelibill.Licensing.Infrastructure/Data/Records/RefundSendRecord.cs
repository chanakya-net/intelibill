namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundSendRecord
{
    public Guid ReservationId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
}
