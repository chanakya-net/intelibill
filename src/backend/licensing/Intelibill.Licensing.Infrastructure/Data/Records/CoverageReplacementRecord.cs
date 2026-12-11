namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageReplacementRecord
{
    public Guid ReplacementId { get; set; }
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public Guid OutgoingShopId { get; set; }
    public string OutgoingShopName { get; set; } = null!;
    public Guid OutgoingAffiliationId { get; set; }
    public Guid IncomingShopId { get; set; }
    public string IncomingShopName { get; set; } = null!;
    public Guid IncomingAffiliationId { get; set; }
    public int Capacity { get; set; }
    public int MemberAllowance { get; set; }
    public DateTimeOffset EffectiveAt { get; set; }
    public DateTimeOffset? PermitDeadline { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public Guid RequesterId { get; set; }
    public int RequesterRevision { get; set; }
    public Guid OperationKey { get; set; }
    public string RequestHash { get; set; } = null!;
    public string SourceHash { get; set; } = null!;
    public string State { get; set; } = null!;
    public string? Reason { get; set; }
    public Guid? ConsentEvent { get; set; }
    public Guid? RevokeEvent { get; set; }
    public Guid? SuccessorTermId { get; set; }
    public DateTimeOffset? IncomingCoverageFrom { get; set; }
}
