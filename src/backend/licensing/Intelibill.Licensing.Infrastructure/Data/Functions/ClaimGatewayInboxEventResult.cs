namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class ClaimGatewayInboxEventResult
{
    public Guid? InboxId { get; set; }
    public string? Kind { get; set; }
    public string? OrderReference { get; set; }
    public string? PaymentReference { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? AttemptId { get; set; }
    public int? Candidates { get; set; }
    public int? Attempts { get; set; }
}
