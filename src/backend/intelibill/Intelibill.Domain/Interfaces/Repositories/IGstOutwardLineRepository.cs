using Intelibill.Domain.Entities;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Interfaces.Repositories;

/// <summary>Minimal sale snapshot projection used only by the GST outward ledger backfill.</summary>
public sealed record UnprojectedSaleSnapshot(Guid SaleId, IssuedInvoiceSnapshot Document);

public interface IGstOutwardLineRepository
{
    /// <summary>Lists documented GST-registered sale IDs for the shop that have no outward ledger rows yet, keyset by sale ID.</summary>
    Task<IReadOnlyList<Guid>> ListUnprojectedSaleIdsAsync(
        Guid shopId,
        Guid? afterSaleId,
        int take,
        CancellationToken cancellationToken = default);

    /// <summary>Loads only the frozen invoice snapshots for the requested sale IDs.</summary>
    Task<IReadOnlyList<UnprojectedSaleSnapshot>> GetSaleSnapshotsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> saleIds,
        CancellationToken cancellationToken = default);

    void AddRange(IEnumerable<GstOutwardLine> lines);
}
