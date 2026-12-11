namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundApprovalRecord
{
    public Guid AccountId { get; set; }
    public Guid ApprovalId { get; set; }
    public Guid ReservationId { get; set; }
    public Guid RefundRequestId { get; set; }
    public Guid OrderId { get; set; }
    public Guid ConfirmationId { get; set; }
    public Guid? AttemptId { get; set; }
    public Guid? ManualReceiptId { get; set; }
    public Guid OperationKey { get; set; }
    public string PayloadHash { get; set; } = null!;
    public string ImpactDigest { get; set; } = null!;
    public Guid AdminId { get; set; }
    public Guid SessionId { get; set; }
    public DateTimeOffset MfaVerifiedAt { get; set; }
    public DateTimeOffset AuthorizedAt { get; set; }
    public DateTimeOffset DecidedAt { get; set; }
    public string ProviderId { get; set; } = null!;
    public string ProviderAccountId { get; set; } = null!;
    public string Environment { get; set; } = null!;
    public string ConfigurationVersion { get; set; } = null!;
    public string RefundPolicyVersion { get; set; } = null!;
    public long PaymentAmountPaise { get; set; }
    public long RequestedAmountPaise { get; set; }
    public long AmountPaise { get; set; }
    public long RemainingBeforePaise { get; set; }
    public long RemainingAfterPaise { get; set; }
    public long ReceiptRevision { get; set; }
    public string Currency { get; set; } = null!;
    public string Reason { get; set; } = null!;
}
