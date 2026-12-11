namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class SubscriptionTermFactRecord
{
    public Guid TermId { get; set; }
    public Guid AccountId { get; set; }
    public string Basis { get; set; } = null!;
    public string BillingPeriod { get; set; } = null!;
    public DateTime AnchorLocal { get; set; }
    public string TimeZone { get; set; } = null!;
    public int PeriodOrdinal { get; set; }
    public string CalendarVersion { get; set; } = null!;
    public string AccessPolicyVersion { get; set; } = null!;
    public int MemberAllowance { get; set; }
    public long? PricePaise { get; set; }
    public string? Currency { get; set; }
    public Guid? PlanVersionId { get; set; }
    public string SourceReference { get; set; } = null!;
    public bool DevelopmentFixture { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
