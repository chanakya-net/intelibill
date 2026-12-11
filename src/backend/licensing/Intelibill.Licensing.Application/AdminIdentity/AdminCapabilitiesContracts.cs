using ErrorOr;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.AdminIdentities;

public sealed record AdminCapabilityUpdate(string?[]? Capabilities, uint ExpectedVersion, string? Reason,
    bool Confirmed, bool Disable = false);

public sealed record AdminCapabilitiesRow(
    Guid Id,
    string Email,
    uint Version,
    string[] Capabilities,
    bool MfaEnrolled,
    bool Disabled,
    bool IsCurrent);
public sealed record AdminCapabilitiesPage(IReadOnlyList<AdminCapabilitiesRow> Items, Guid? NextCursor);

public interface IAdminCapabilitiesStore
{
    Task<ErrorOr<T>> InTransactionAsync<T>(Func<CancellationToken, Task<ErrorOr<T>>> operation, CancellationToken token);
    Task LockOwnerFenceAsync(CancellationToken token);
    Task<(AdminIdentity? Actor, AdminIdentity? Target)> LockIdentitiesAsync(Guid actorId, Guid targetId, CancellationToken token);
    Task<AdminSession?> LockSessionAsync(AdminSessionCaller caller, CancellationToken token);
    Task<bool> HasOtherRecoverableOwnerAsync(Guid adminId, CancellationToken token);
    Task<IReadOnlyList<AdminIdentity>> ListAsync(Guid? after, int take, CancellationToken token);
    Task<IReadOnlyList<AdminSession>> LockTargetSessionsAsync(Guid adminId, CancellationToken token);
    Task RevokeSessionsAsync(IReadOnlyList<AdminSession> sessions, DateTimeOffset now, CancellationToken token);
    Task FlushAsync(CancellationToken token);
    void Add(ProviderAuditEvent auditEvent);
}

internal static class AdminCapabilityReasons
{
    internal static AuditReason? ParseReason(string? reason) => reason switch
    {
        "responsibilities-changed" => AuditReason.AdminResponsibilitiesChanged,
        "access-review" => AuditReason.AdminAccessReviewed,
        "access-withdrawn" => AuditReason.AdminAccessWithdrawn,
        _ => null,
    };
}
