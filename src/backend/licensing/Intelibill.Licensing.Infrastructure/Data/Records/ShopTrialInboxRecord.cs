namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopTrialInboxRecord
{
    public Guid EventId { get; set; }
    public Guid ShopId { get; set; }
    public Guid ActorId { get; set; }
    public Guid OperationKey { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? TermId { get; set; }
    public Guid ReplayId { get; set; }
    public string Digest { get; set; } = null!;
    public string Status { get; set; } = null!;
    public string? Reason { get; set; }
}
