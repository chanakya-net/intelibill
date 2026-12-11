using ErrorOr;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>The invitation page's authority check: recent MFA and persisted platform ownership.</summary>
public sealed class AuthorizeInvitationManagementQueryHandler(IAdminInvitationStore store, ApplicationClock clock)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    public Task<ErrorOr<string>> Handle(AuthorizeInvitationManagementQuery query, CancellationToken cancellationToken) =>
        InvitationAuthority.AuthorizeAsync(store, clock.Time, query.Actor, cancellationToken);
#pragma warning restore CA1062
}
