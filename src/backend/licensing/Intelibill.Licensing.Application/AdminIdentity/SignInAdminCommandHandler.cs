using ErrorOr;
using Intelibill.Licensing.Application.Bootstrap;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// Opens a provider session for a matching password and a live authenticator code. An unknown account or a malformed
/// password still costs one password check.
/// </summary>
public sealed class SignInAdminCommandHandler(IAdminSessionStore sessions, AdminCredentialSecrets secrets)
{
    // BCrypt cost matches issued credentials so an absent account also incurs the password check.
    private const string DummyHash = "$2a$12$NWpJQSOVZnhhNj/xRbce9OC13H4oFaYY7JKO1ls74MlFszrCNuoJm";

    public Task<ErrorOr<AdminSessionGrant>> Handle(SignInAdminCommand command, CancellationToken cancellationToken)
    {
        var (email, password, otp) = command;
        var normalizedEmail = BootstrapValidation.NormalizeEmail(email);
        return sessions.OpenAsync(normalizedEmail, hash => Matches(password, hash), otp, cancellationToken);
    }

    private bool Matches(string? password, string? hash)
    {
        var valid = BootstrapValidation.IsPasswordValid(password);
        var matches = secrets.Secrets.VerifyPassword(valid ? password! : "invalid-password", hash ?? DummyHash);
        return valid && hash is not null && matches;
    }
}
