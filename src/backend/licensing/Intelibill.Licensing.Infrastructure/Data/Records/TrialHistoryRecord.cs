namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class TrialHistoryRecord
{
    public Guid ShopId { get; set; }
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public Guid EventId { get; set; }
    public Guid OperationKey { get; set; }
    public Guid ActorId { get; set; }
    public Guid MembershipId { get; set; }
    public long AuthorityVersion { get; set; }
    public Guid PolicyId { get; set; }
    public int PolicyRevision { get; set; }
    public string TermsVersion { get; set; } = null!;
    public int MemberCap { get; set; }
    public int AccountTrialCap { get; set; }
    public int ActiveMembers { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public DateTimeOffset AppliedAt { get; set; }
    public string ConsentDigest { get; set; } = null!;
    public bool DevelopmentFixture { get; set; }
    public string ComputationVersion { get; set; } = null!;
}
