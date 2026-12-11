namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CheckoutOrderRecord
{
    public Guid AccountId { get; set; }
    public Guid OrderId { get; set; }
    public Guid ActorId { get; set; }
    public Guid OperationKey { get; set; }
    public string RequestHash { get; set; } = null!;
    public Guid ReplayId { get; set; }
    public Guid? TermId { get; set; }
    public int QuoteRevision { get; set; }
    public long AmountPaise { get; set; }
    public int ShopCount { get; set; }
    public string ShopHash { get; set; } = null!;
    public string SnapshotHash { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string Snapshot { get; set; } = null!;
    public string BusinessReference { get; set; } = null!;
}
