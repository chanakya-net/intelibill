using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Bootstrap;

/// <summary>The first owner's MFA-pending enrollment credential, issued by both setup consumption and resumption.</summary>
internal static class BootstrapEnrollments
{
    internal static EnrollmentGrant Issue(IBootstrapStore store, IBootstrapSecrets secrets, Guid id, DateTimeOffset now)
    {
        var credential = secrets.CreateEnrollment();
        var expiry = now.AddMinutes(15);
        store.Add(new BootstrapEnrollmentCredential(Guid.NewGuid(), id, credential.Digest, now, expiry));
        return new EnrollmentGrant(credential, expiry);
    }
}
