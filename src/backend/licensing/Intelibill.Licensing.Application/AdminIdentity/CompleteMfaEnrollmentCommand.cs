namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// Completes authenticator enrollment with the submitted first code (absent when the body gave none) for the
/// administrator whose MFA-pending enrollment credential has the digest <paramref name="CredentialDigest"/>.
/// </summary>
public sealed record CompleteMfaEnrollmentCommand(Guid AdminId, string CredentialDigest, string? Otp)
{
    /// <summary>The digest and code are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(CompleteMfaEnrollmentCommand);
}
