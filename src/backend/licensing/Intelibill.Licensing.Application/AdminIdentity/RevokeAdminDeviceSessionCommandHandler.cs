using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>Revokes one of the caller's device sessions for a recognised reason; the store re-checks authority.</summary>
public sealed class RevokeAdminDeviceSessionCommandHandler(IAdminSessionStore sessions)
{
    public Task<ErrorOr<Success>> Handle(RevokeAdminDeviceSessionCommand command, CancellationToken token)
    {
        var (caller, targetId, reason) = command;
        AuditReason? code = reason switch
        {
            "device-unused" => AuditReason.DeviceUnused,
            "device-unrecognized" => AuditReason.DeviceUnrecognized,
            _ => null,
        };
        return code is { } selected ? sessions.RevokeDeviceAsync(caller, targetId, selected, token)
            : Task.FromResult<ErrorOr<Success>>(Errors.Admin.SessionReasonRequired);
    }
}
