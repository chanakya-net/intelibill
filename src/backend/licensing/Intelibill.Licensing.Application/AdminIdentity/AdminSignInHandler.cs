using ErrorOr;
using Intelibill.Licensing.Application.Bootstrap;

namespace Intelibill.Licensing.Application.AdminIdentities;

public sealed class AdminSignInHandler(IAdminSessionStore sessions, IBootstrapSecrets secrets)
{
    // BCrypt cost matches issued credentials so an absent account also incurs the password check.
    private const string DummyHash = "$2a$12$NWpJQSOVZnhhNj/xRbce9OC13H4oFaYY7JKO1ls74MlFszrCNuoJm";

    public Task<ErrorOr<AdminSessionGrant>> HandleAsync(string? email, string? password, string? otp, CancellationToken cancellationToken)
    {
        var normalizedEmail = BootstrapValidation.NormalizeEmail(email);
        return sessions.OpenAsync(normalizedEmail, hash => Matches(password, hash), otp, cancellationToken);
    }

    private bool Matches(string? password, string? hash)
    {
        var valid = BootstrapValidation.IsPasswordValid(password);
        var matches = secrets.VerifyPassword(valid ? password! : "invalid-password", hash ?? DummyHash);
        return valid && hash is not null && matches;
    }
}
