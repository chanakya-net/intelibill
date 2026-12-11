using ErrorOr;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>Issues the setup secret for the enrollment credential's administrator.</summary>
public sealed class StartMfaEnrollmentCommandHandler(IAdminMfaEnrollment enrollment)
{
    public Task<ErrorOr<AdminMfaSetup>> Handle(StartMfaEnrollmentCommand command, CancellationToken cancellationToken)
    {
        var (adminId, credentialDigest) = command;
        return enrollment.StartAsync(adminId, credentialDigest, cancellationToken);
    }
}
