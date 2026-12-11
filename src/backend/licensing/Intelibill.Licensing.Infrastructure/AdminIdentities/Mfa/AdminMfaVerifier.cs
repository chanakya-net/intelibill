using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Infrastructure.AdminIdentities.Mfa;

internal sealed class AdminMfaVerifier(AdminMfaStore store, AdminMfaKeys keys, TimeProvider clock) : IAdminMfaVerifier
{
    public Task<ErrorOr<AdminMfaProof>> ConsumeTotpAsync(
        Guid provedAdminId, string? otp, CancellationToken cancellationToken) =>
        WithEnrolledAsync(provedAdminId, (totp, now) =>
            Task.FromResult(ConsumeStep(keys, totp, otp, now)), cancellationToken);

    internal static ErrorOr<AdminMfaProof> ConsumeStep(AdminMfaKeys keys, AdminTotp totp, string? otp, DateTimeOffset now)
    {
        var match = AdminMfaEnrollmentService.VerifyStep(keys, totp, otp, now);
        if (match.IsError)
        {
            return match.Errors;
        }

        totp.AcceptStep(match.Value);
        return new AdminMfaProof(now);
    }

    public Task<ErrorOr<AdminMfaProof>> ConsumeRecoveryCodeAsync(
        Guid provedAdminId, string? recoveryCode, CancellationToken cancellationToken) =>
        WithEnrolledAsync(provedAdminId, async (totp, now) =>
        {
            var normalized = AdminRecoveryRules.NormalizeCode(recoveryCode);
            if (normalized is null)
            {
                return Errors.Mfa.InvalidRecoveryCode;
            }

            var digest = keys.HashRecovery(totp, normalized);
            if (digest is null)
            {
                return Errors.Mfa.KeyUnavailable;
            }

            var code = await store.ReadRecoveryAsync(provedAdminId, digest, cancellationToken);
            if (code is null)
            {
                return Errors.Mfa.InvalidRecoveryCode;
            }

            code.Consume(now);
            totp.ResetAttempts();
            return new AdminMfaProof(now);
        }, cancellationToken);

    private Task<ErrorOr<AdminMfaProof>> WithEnrolledAsync(Guid adminId,
        Func<AdminTotp, DateTimeOffset, Task<ErrorOr<AdminMfaProof>>> operation,
        CancellationToken cancellationToken) =>
        store.WithAdminShareAsync<AdminMfaProof>(adminId, async admin =>
        {
            if (admin.MfaEnrolledAt is null || admin.DeactivatedAt is not null)
            {
                return Errors.Mfa.Unavailable;
            }

            var totp = await store.LockTotpAsync(adminId, cancellationToken);
            if (totp?.LastAcceptedStep is null)
            {
                return Errors.Mfa.Unavailable;
            }

            var now = clock.GetUtcNow();
            if (CheckBudget(totp, now) is { } error)
            {
                return error;
            }

            return await operation(totp, now);
        }, cancellationToken);

    internal static Error? CheckBudget(AdminTotp totp, DateTimeOffset now) =>
        totp.TakeAttempt(now) is { } retryAt ? Errors.Mfa.Throttled(retryAt) : null;
}
