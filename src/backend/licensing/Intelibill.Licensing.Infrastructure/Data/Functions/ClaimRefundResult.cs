namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class ClaimRefundResult
{
    public Guid? ReservationId { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? OrderId { get; set; }
    public Guid? AttemptId { get; set; }
    public string? ProviderId { get; set; }
    public string? ProviderAccountId { get; set; }
    public string? Environment { get; set; }
    public string? ConfigurationVersion { get; set; }
    public string? PaymentReference { get; set; }
    public string? OrderReference { get; set; }
    public long? AmountPaise { get; set; }
    public long? PaymentAmountPaise { get; set; }
    public string? Currency { get; set; }
    public bool? Sent { get; set; }
    public string? RefundReference { get; set; }
    public string? CandidateReference { get; set; }
}
