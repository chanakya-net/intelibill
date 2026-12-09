using Intelibill.Domain.Entities;

namespace Intelibill.Domain.Interfaces.Repositories;

public interface IPartyGstLookupSnapshotRepository
{
    void Add(PartyGstLookupSnapshot snapshot);
}
