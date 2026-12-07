using ErrorOr;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Common.Gst;

/// <summary>
/// Computes canonical JSON figures and their lowercase hex SHA-256 hash for one GST return type.
/// Runs inside the caller's transaction after posting-period and GST-return locks are acquired.
/// </summary>
public interface IGstReturnFiguresSource
{
    GstReturnType Type { get; }

    Task<ErrorOr<GstReturnFigures>> ComputeAsync(
        GstReturnPeriodKey key,
        CancellationToken cancellationToken = default);
}
