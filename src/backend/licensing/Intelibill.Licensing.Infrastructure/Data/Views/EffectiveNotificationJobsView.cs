namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class EffectiveNotificationJobsView
{
    public Guid? Id { get; set; }
    public Guid? AccountId { get; set; }
    public string? ScopeKind { get; set; }
    public Guid? ScopeId { get; set; }
    public string? RecipientKey { get; set; }
    public Guid? RecipientUserId { get; set; }
    public Guid? ContactId { get; set; }
    public string? Audience { get; set; }
    public string? Purpose { get; set; }
    public string? SourceKind { get; set; }
    public Guid? SourceId { get; set; }
    public string? SourceRevision { get; set; }
    public string? Threshold { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public DateTimeOffset? EffectiveDeadlineAt { get; set; }
    public string? TimeZone { get; set; }
    public string? Locale { get; set; }
    public string[]? AllowedChannels { get; set; }
    public string? Status { get; set; }
    public string? TemplateKey { get; set; }
    public System.Text.Json.JsonDocument? TemplateArguments { get; set; }
    public string? DestinationHint { get; set; }
    public byte[]? DestinationHash { get; set; }
    public string? ProtectedDestination { get; set; }
    public DateTimeOffset? PlannedAt { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
}
