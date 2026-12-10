namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// Starts authenticator enrollment for the administrator whose MFA-pending enrollment credential has the digest
/// <paramref name="CredentialDigest"/>.
/// </summary>
public sealed record StartMfaEnrollmentCommand(Guid AdminId, string CredentialDigest)
{
    /// <summary>The credential digest is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(StartMfaEnrollmentCommand);
}
