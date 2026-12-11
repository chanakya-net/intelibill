namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ComplimentaryGrantRecord
{
    public Guid GrantId { get; set; }
    public Guid AccountId { get; set; }
    public Guid TermId { get; set; }
    public string Basis { get; set; } = null!;
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public string CoverageMode { get; set; } = null!;
    public int ShopCapacity { get; set; }
    public int MemberAllowance { get; set; }
    public string PolicyVersion { get; set; } = null!;
    public long GrantedVersion { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string BusinessReference { get; set; } = null!;
}
