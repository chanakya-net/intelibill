using Intelibill.Licensing.Application.Bootstrap;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// The constant-cost administrator password check: an unknown account or a malformed password still costs one BCrypt
/// verification.
/// </summary>
internal static class AdminPasswordCheck
{
    // BCrypt cost matches issued credentials so an absent account also incurs the password check.
    private const string DummyHash = "$2a$12$NWpJQSOVZnhhNj/xRbce9OC13H4oFaYY7JKO1ls74MlFszrCNuoJm";

    internal static bool PasswordMatches(IBootstrapSecrets secrets, string? password, string? hash)
    {
        var valid = BootstrapValidation.IsPasswordValid(password);
        var matches = secrets.VerifyPassword(valid ? password! : "invalid-password", hash ?? DummyHash);
        return valid && hash is not null && matches;
    }
}
