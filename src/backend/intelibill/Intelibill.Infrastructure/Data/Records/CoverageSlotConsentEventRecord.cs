namespace Intelibill.Infrastructure.Data.Records;

internal sealed class CoverageSlotConsentEventRecord
{
    public Guid Id { get; set; }
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public Guid AssignmentId { get; set; }
    public Guid AffiliationRequestId { get; set; }
    public Guid TermId { get; set; }
    public Guid ActorId { get; set; }
    public Guid MembershipId { get; set; }
    public long AuthorityVersion { get; set; }
    public Guid OperationKey { get; set; }
    public string Kind { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CoverageEndsAt { get; set; }
    public int MemberAllowance { get; set; }
    public int? ActiveMembers { get; set; }
    public string? SeatHash { get; set; }
}
