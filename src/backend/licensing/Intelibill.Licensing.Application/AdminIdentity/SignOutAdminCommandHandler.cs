namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// Ends the refresh family the browser presented; without one, ends the device session its access token names, if any.
/// </summary>
public sealed class SignOutAdminCommandHandler(IAdminRefreshCredentials credentials, IAdminSessionStore sessions)
{
    public async Task Handle(SignOutAdminCommand command, CancellationToken token)
    {
        var (refresh, access) = command;
        if (await credentials.EndAsync(refresh, token) || access is null)
        {
            return;
        }

        await sessions.SignOutDeviceAsync(access, token);
    }
}
