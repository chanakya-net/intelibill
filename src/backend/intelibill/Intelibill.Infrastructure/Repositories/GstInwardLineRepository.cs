using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class GstInwardLineRepository(ApplicationDbContext db) : IGstInwardLineRepository
{
    public Task AddRangeAsync(IReadOnlyList<GstInwardLine> rows, CancellationToken ct) =>
        db.Set<GstInwardLine>().AddRangeAsync(rows, ct);

    public async Task<IReadOnlyList<GstInwardLine>> GetOriginalsAsync(Guid shopId, Guid billId, CancellationToken ct) =>
        await db.Set<GstInwardLine>().AsNoTracking()
            .Where(line => line.ShopId == shopId && line.SupplierBillId == billId && line.EntryKind == GstProjectionEntryKind.Original)
            .ToListAsync(ct);
}
