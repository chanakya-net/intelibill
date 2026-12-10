using ErrorOr;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// Consumes the presented refresh credential and issues its single successor in the same session; a consumed credential
/// presented again ends the whole session.
/// </summary>
public sealed class RefreshAdminSessionCommandHandler(IAdminRefreshCredentials credentials)
{
    public Task<ErrorOr<AdminSessionGrant>> Handle(RefreshAdminSessionCommand command, CancellationToken cancellationToken) =>
        credentials.RotateAsync(command.RefreshCredential, cancellationToken);
}
