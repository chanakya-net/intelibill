namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageSlotAssignmentRecord
{
    public Guid AssignmentId { get; set; }
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public Guid OrderId { get; set; }
    public Guid ShopId { get; set; }
    public Guid AffiliationRequestId { get; set; }
    public string ShopName { get; set; } = null!;
    public Guid RequesterId { get; set; }
    public int RequesterRevision { get; set; }
    public Guid OperationKey { get; set; }
    public int Capacity { get; set; }
    public int MemberAllowance { get; set; }
    public long CancellationRevision { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CoverageEndsAt { get; set; }
    public string State { get; set; } = null!;
    public string? Reason { get; set; }
    public Guid? ConsentEvent { get; set; }
    public DateTimeOffset? AppliedAt { get; set; }
}
