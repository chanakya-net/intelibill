using ErrorOr;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>The invitation page's authority check: recent MFA and persisted platform ownership.</summary>
public sealed class AuthorizeInvitationManagementQueryHandler(IAdminInvitationStore store, ApplicationClock clock)
{
    public Task<ErrorOr<string>> Handle(AuthorizeInvitationManagementQuery query, CancellationToken cancellationToken) =>
        InvitationAuthority.AuthorizeAsync(store, clock.Time, query.Actor, cancellationToken);
}
