using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

public interface ICoverageSlotAssignmentStore
{
    Task<ErrorOr<CoverageSlotAssignmentV1>> RequestAsync(
        Guid account,
        Guid term,
        Guid actor,
        AssignUnusedCoverageSlotV1 command,
        CancellationToken ct);
    Task<ErrorOr<CoverageSlotTermV1>> ReadAsync(Guid account, Guid term, int page, CancellationToken ct);
    Task<ErrorOr<CoverageSlotAssignmentV1>> RecoverAsync(Guid account, Guid term, Guid actor, Guid key, CancellationToken ct);
    Task<ErrorOr<CoverageSlotAssignmentV1>> OwnerAsync(Guid account, Guid shop, Guid assignment, CancellationToken ct);
}
