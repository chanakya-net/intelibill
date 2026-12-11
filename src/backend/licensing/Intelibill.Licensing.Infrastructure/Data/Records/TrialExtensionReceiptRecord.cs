namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class TrialExtensionReceiptRecord
{
    public Guid ExtensionId { get; set; }
    public Guid AccountId { get; set; }
    public Guid ShopId { get; set; }
    public Guid OperationKey { get; set; }
    public Guid AdminId { get; set; }
    public Guid SessionId { get; set; }
    public string ShopName { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public string ReviewReference { get; set; } = null!;
    public string PayloadDigest { get; set; } = null!;
    public string SourceHash { get; set; } = null!;
    public long ExpectedVersion { get; set; }
    public bool AccountTrialCapReached { get; set; }
}
