using System.Text.RegularExpressions;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>Persistence for administrator recovery. Every member runs inside <see cref="InTransactionAsync{T}"/>.</summary>
public interface IAdminRecoveryStore
{
    /// <summary>Runs <paramref name="operation"/> in one transaction and saves whatever it staged, refusals included.</summary>
    Task<T> InTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken);

    Task LockOwnerFenceAsync(CancellationToken cancellationToken);

    /// <summary>Locks the administrator row for <paramref name="normalizedEmail"/>, the order every MFA change uses.</summary>
    Task<AdminIdentity?> LockByEmailAsync(string? normalizedEmail, CancellationToken cancellationToken);

    /// <summary>Locks the reviewer and the target in id order so two reviewers cannot deadlock.</summary>
    Task<(AdminIdentity? Reviewer, AdminIdentity? Target)> LockReviewAsync(Guid reviewerId, string normalizedEmail,
        CancellationToken cancellationToken);

    /// <summary>Locks the specific reviewer session after the administrator rows.</summary>
    Task<AdminSession?> LockReviewerSessionAsync(AdminSessionCaller caller, CancellationToken cancellationToken);

    /// <summary>Consumes a valid unused code, with a continuation required for the last code.</summary>
    Task<RecoveryCodeUse> ConsumeRecoveryCodeAsync(Guid adminId, string normalizedCode, bool hasContinuation,
        DateTimeOffset now, CancellationToken cancellationToken);

    Task<AdminRecovery?> LockResetAsync(Guid adminId, string grantDigest, CancellationToken cancellationToken);

    /// <summary>Active, MFA-enrolled platform owners other than <paramref name="exceptAdminId"/>.</summary>
    Task<int> CountRecoverableOwnersAsync(Guid exceptAdminId, CancellationToken cancellationToken);

    /// <summary>
    /// Ends every session of the administrator, retires the authenticator, open enrollment credentials and
    /// open reset grants, and returns the identity to MFA-pending. Unused recovery codes survive only
    /// when <paramref name="keepRecoveryCodes"/> is set, so the holder can re-enter if enrollment lapses.
    /// </summary>
    Task ResetMfaAsync(AdminIdentity admin, DateTimeOffset now, bool keepRecoveryCodes, CancellationToken cancellationToken);

    /// <summary>Revokes the administrator's open enrollment credentials so one stays live at most.</summary>
    Task RevokeEnrollmentAsync(Guid adminId, DateTimeOffset now, CancellationToken cancellationToken);

    void Add(AdminRecovery recovery);
    void Add(BootstrapEnrollmentCredential credential);
    void Add(ProviderAuditEvent auditEvent);
}

public enum RecoveryCodeUse
{
    Invalid,
    Consumed,
    ContinuationRequired,
    FinalCodeConsumed,
}

/// <summary>The raw review request. Parsing turns it into closed evidence or refuses it.</summary>
public sealed record AdminRecoveryReview(string? Email, string? Reason, string? Verification,
    string? EvidenceReference, bool? Confirmed);

public sealed record IssuedRecoveryReset(Guid RecoveryId, string ResetToken, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(IssuedRecoveryReset);
}

public static partial class AdminRecoveryRules
{
    /// <summary>Accepts 32 hexadecimal digits, optionally grouped by dashes as issued.</summary>
    public static string? NormalizeCode(string? input)
    {
        if (input is null || input.Length is not (32 or 35))
        {
            return null;
        }

        var normalized = input.Replace("-", "", StringComparison.Ordinal);
        return normalized.Length == 32 && normalized.All(char.IsAsciiHexDigit) ? normalized.ToUpperInvariant() : null;
    }

#pragma warning disable CA1062 // An explicit null guard on review would change exception behavior.
    public static AdminRecoveryEvidence? ParseEvidence(AdminRecoveryReview review)
    {
        AdminRecoveryReason? reason = review.Reason switch
        {
            "authenticator-lost" => AdminRecoveryReason.AuthenticatorLost,
            "recovery-codes-lost" => AdminRecoveryReason.RecoveryCodesLost,
            "suspected-compromise" => AdminRecoveryReason.SuspectedCompromise,
            _ => null,
        };
        AdminRecoveryVerification? verification = review.Verification switch
        {
            "video-call" => AdminRecoveryVerification.VideoCall,
            "in-person" => AdminRecoveryVerification.InPerson,
            "verified-callback" => AdminRecoveryVerification.VerifiedCallback,
            _ => null,
        };
        return review.Confirmed == true && reason is { } r && verification is { } v
            && review.EvidenceReference is { } reference && ReferencePattern().IsMatch(reference)
            ? new AdminRecoveryEvidence(r, v, reference) : null;
    }
#pragma warning restore CA1062

    // A ticket-style reference only: no spaces, no '@', so it cannot carry an address or a narrative.
    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._:#/-]{2,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ReferencePattern();
}
