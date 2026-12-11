namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class ClaimPendingPaymentResult
{
    public Guid? AccountId { get; set; }
    public Guid? AttemptId { get; set; }
}
