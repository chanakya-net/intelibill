using ErrorOr;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>Verifies the first authenticator code and issues the recovery codes; attempts are throttled.</summary>
public sealed class CompleteMfaEnrollmentCommandHandler(IAdminMfaEnrollment enrollment)
{
    public Task<ErrorOr<AdminMfaCompletion>> Handle(CompleteMfaEnrollmentCommand command, CancellationToken cancellationToken)
    {
        var (adminId, credentialDigest, otp) = command;
        return enrollment.CompleteAsync(adminId, credentialDigest, otp, cancellationToken);
    }
}
