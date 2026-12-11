namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundAttemptRecord
{
    public Guid ReservationId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ApprovalId { get; set; }
    public Guid DecisionId { get; set; }
    public Guid RefundRequestId { get; set; }
    public Guid ConfirmationId { get; set; }
    public Guid OrderId { get; set; }
    public Guid AttemptId { get; set; }
    public string ProviderId { get; set; } = null!;
    public string ProviderAccountId { get; set; } = null!;
    public string Environment { get; set; } = null!;
    public string ConfigurationVersion { get; set; } = null!;
    public string OrderReference { get; set; } = null!;
    public string PaymentReference { get; set; } = null!;
    public string Affiliations { get; set; } = null!;
    public Guid? Predecessor { get; set; }
    public long CapacityRevision { get; set; }
    public long AmountPaise { get; set; }
    public string Currency { get; set; } = null!;
    public long PaymentAmountPaise { get; set; }
}
