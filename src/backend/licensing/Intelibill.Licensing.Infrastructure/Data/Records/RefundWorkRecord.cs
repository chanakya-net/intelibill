namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundWorkRecord
{
    public Guid ReservationId { get; set; }
    public Guid? Token { get; set; }
    public DateTimeOffset DueAt { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public string State { get; set; } = "Reserved";
    public short Checks { get; set; }
    public bool WakePending { get; set; }
    public string? RefundReference { get; set; }
    public string? CandidateReference { get; set; }
    public DateTimeOffset? LastCheck { get; set; }
    public string? Reason { get; set; }
}
