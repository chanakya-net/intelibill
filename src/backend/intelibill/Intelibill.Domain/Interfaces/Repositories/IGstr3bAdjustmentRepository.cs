using ErrorOr;
using Intelibill.Domain.Entities;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Interfaces.Repositories;

public interface IGstr3bAdjustmentRepository
{
    Task<Gstr3bAdjustmentSource?> GetAsync(Guid shopId, Guid adjustmentId, CancellationToken ct);

    Task<bool> HasReversalAsync(Guid shopId, Guid periodId, Guid adjustmentId, CancellationToken ct);

    Task<RowLockOutcome> LockRcmSourceAsync(GstReturnPeriodKey key, Guid rcmDocumentId, CancellationToken ct);

    Task<ErrorOr<Success>> ValidateRcmOffsetAsync(
        GstReturnPeriodKey key, Guid rcmDocumentId, Gstr3bAmounts requested, CancellationToken ct);

    Task AddAsync(Gstr3bAdjustment adjustment, CancellationToken ct);
}

public sealed record Gstr3bAdjustmentSource(Gstr3bAdjustment Adjustment, GstReturnPeriodKey Period);
