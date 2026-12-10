using ErrorOr;
using Intelibill.Licensing.Application.Bootstrap;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// Opens a provider session for a matching password and a live authenticator code. An unknown account or a malformed
/// password still costs one password check.
/// </summary>
public sealed class SignInAdminCommandHandler(IAdminSessionStore sessions, AdminCredentialSecrets secrets)
{
    public Task<ErrorOr<AdminSessionGrant>> Handle(SignInAdminCommand command, CancellationToken cancellationToken)
    {
        var (email, password, otp) = command;
        var normalizedEmail = BootstrapValidation.NormalizeEmail(email);
        return sessions.OpenAsync(
            normalizedEmail,
            hash => AdminPasswordCheck.PasswordMatches(secrets.Secrets, password, hash),
            otp,
            cancellationToken);
    }
}
