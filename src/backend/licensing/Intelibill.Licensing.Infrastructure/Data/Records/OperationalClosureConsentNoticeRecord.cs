namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalClosureConsentNoticeRecord
{
    public Guid ProposalId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public Guid ActorId { get; set; }
    public Guid OperationKey { get; set; }
}
