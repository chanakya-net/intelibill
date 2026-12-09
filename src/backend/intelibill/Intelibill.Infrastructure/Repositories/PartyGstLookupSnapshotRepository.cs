using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class PartyGstLookupSnapshotRepository(ApplicationDbContext db) : IPartyGstLookupSnapshotRepository
{
    public void Add(PartyGstLookupSnapshot snapshot) => db.PartyGstLookupSnapshots.Add(snapshot);
}
