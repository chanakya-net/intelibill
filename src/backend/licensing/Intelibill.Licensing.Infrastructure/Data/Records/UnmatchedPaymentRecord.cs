namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class UnmatchedPaymentRecord
{
    public Guid CaseId { get; set; }
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid? AttemptId { get; set; }
    public Guid? ManualReceiptId { get; set; }
    public Guid? InboxId { get; set; }
    public string Classification { get; set; } = null!;
    public long ExpectedAmountPaise { get; set; }
    public string ExpectedCurrency { get; set; } = null!;
    public long ObservedAmountPaise { get; set; }
    public string ObservedCurrency { get; set; } = null!;
    public string ProviderId { get; set; } = null!;
    public string ReceivingAccountId { get; set; } = null!;
    public string Environment { get; set; } = null!;
    public string ConfigurationVersion { get; set; } = null!;
    public string? ProviderOrderReference { get; set; }
    public string? ProviderPaymentReference { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
    public DateTimeOffset? CapturedAt { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
}
