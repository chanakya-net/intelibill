namespace Intelibill.Domain.Entities;

public sealed class TallyExportItem
{
    public Guid ShopId { get; init; }
    public Guid BatchId { get; init; }
    public string RecordKind { get; init; } = "";
    public string RemoteId { get; init; } = "";
    public string Action { get; init; } = "";
    public string ContentSha256 { get; init; } = "";
    public string VoucherNumber { get; init; } = "";
    public string VoucherType { get; init; } = "";
    public bool IsStockOnly { get; init; }
    public DateOnly VoucherDate { get; init; }
}
