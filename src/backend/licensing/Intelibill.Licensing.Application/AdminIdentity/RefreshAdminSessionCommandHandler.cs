using ErrorOr;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// Consumes the presented refresh credential and issues its single successor in the same session; a consumed credential
/// presented again ends the whole session.
/// </summary>
public sealed class RefreshAdminSessionCommandHandler(IAdminRefreshCredentials credentials)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    public Task<ErrorOr<AdminSessionGrant>> Handle(RefreshAdminSessionCommand command, CancellationToken cancellationToken) =>
        credentials.RotateAsync(command.RefreshCredential, cancellationToken);
#pragma warning restore CA1062
}
