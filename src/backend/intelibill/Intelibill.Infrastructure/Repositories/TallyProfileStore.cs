using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class TallyProfileStore(ApplicationDbContext db) : ITallyProfileStore
{
    public async Task<IReadOnlyList<TallyLedgerMapping>> GetMappingsAsync(Guid shopId, CancellationToken ct)
    {
        var mappings = await db.Set<TallyLedgerMapping>().Where(mapping => mapping.ShopId == shopId).ToListAsync(ct);
        return mappings.OrderBy(mapping => mapping.Role, StringComparer.Ordinal)
            .ThenBy(mapping => mapping.Qualifier, StringComparer.Ordinal)
            .ToList();
    }

    public void ReplaceMappings(
        Guid shopId,
        IReadOnlyList<TallyLedgerMapping> saved,
        IReadOnlyList<TallyLedgerMappingDto> requested)
    {
        var existing = saved.ToDictionary(mapping => (mapping.Role, mapping.Qualifier));
        foreach (var mapping in requested)
        {
            if (!existing.Remove((mapping.Role, mapping.Qualifier), out var row))
            {
                row = new TallyLedgerMapping { ShopId = shopId, Role = mapping.Role, Qualifier = mapping.Qualifier };
                db.Add(row);
            }

            row.SetNames(mapping.LedgerName, mapping.ParentGroup);
        }

        db.RemoveRange(existing.Values);
    }

    public Task<string?> FindPartyNameCollisionAsync(
        Guid shopId,
        IReadOnlyList<TallyLedgerMappingDto> mappings,
        CancellationToken ct)
    {
        var names = mappings.Where(mapping => !TallyProfileRules.IsGroupRole(mapping.Role))
            .Select(mapping => mapping.LedgerName.ToUpperInvariant())
            .ToArray();

        return db.Set<TallyPartyLedger>()
            .Where(party => party.ShopId == shopId && names.Contains(party.LedgerNameKey))
            .Select(party => party.LedgerName)
            .FirstOrDefaultAsync(ct);
    }
}
