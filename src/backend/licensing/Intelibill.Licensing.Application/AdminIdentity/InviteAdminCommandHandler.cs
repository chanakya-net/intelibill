using Intelibill.Licensing.Application.Audit;
using ErrorOr;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// A platform owner with recent MFA invites an administrator by email: the open invitation for that address is
/// superseded, a one-use link is mailed, and an undelivered invitation is retired again.
/// </summary>
public sealed class InviteAdminCommandHandler(IAdminInvitationStore store, AdminCredentialSecrets secrets,
    AdminInvitationMail mail, ApplicationClock clock, AuditEvidenceFactory audit)
{
    public async Task<ErrorOr<IssuedInvitation>> Handle(InviteAdminCommand command, CancellationToken cancellationToken)
    {
        var (actor, email) = command;
        var authority = await InvitationAuthority.AuthorizeAsync(store, clock.Time, actor, cancellationToken);
        if (authority.IsError)
        {
            return authority.Errors;
        }

        var normalized = BootstrapValidation.NormalizeEmail(email);
        if (normalized is null)
        {
            return Errors.Invitation.InvalidEmail;
        }

        var secret = secrets.Secrets.CreateInvitation();
        var issued = await store.InTransactionAsync(token => IssueAsync(actor, normalized, secret.Digest, token), cancellationToken);
        if (issued.IsError)
        {
            return issued.Errors;
        }

        var link = new Uri(authority.Value + "/auth/invitation#token=" + secret.Value);
        var invitation = issued.Value;
        if (await mail.Mailer.TrySendAsync(new AdminInvitationMessage(email!, link, invitation.ExpiresAt), cancellationToken))
        {
            return new IssuedInvitation(invitation.Id, invitation.ExpiresAt);
        }

        // Nobody received the token, so retiring the row only removes an unusable invitation.
        await store.RetireUndeliveredAsync(invitation.Id, actor.AdminId, clock.Time.GetUtcNow(), CancellationToken.None);
        return Errors.Invitation.DeliveryUnavailable;
    }

    private async Task<ErrorOr<AdminInvitation>> IssueAsync(
        ProviderActor actor, string email, string digest, CancellationToken cancellationToken)
    {
        var owner = await store.LockInviterAsync(actor.AdminId, cancellationToken);
        var caller = actor.Session;
        var session = caller is null ? null : await store.LockInviterSessionAsync(caller, cancellationToken);
        await store.LockEmailAsync(email, cancellationToken);
        var now = clock.Time.GetUtcNow();
        if (owner is not { IsPlatformOwner: true, MfaEnrolledAt: not null, DeactivatedAt: null })
        {
            return Errors.Admin.InvitationAccessDenied;
        }

        if (caller is not null && (session is null || now >= caller.AccessExpiresAt || !session.IsLiveAt(now)))
        {
            return Errors.Admin.SessionEnded;
        }

        if (!(actor with { MfaVerifiedAt = session?.MfaVerifiedAt ?? actor.MfaVerifiedAt }).HasRecentMfa(now))
        {
            return Errors.Admin.InvitationRecentMfaRequired;
        }

        if (await store.AdminExistsAsync(email, cancellationToken))
        {
            return Errors.Invitation.AlreadyAdmin;
        }

        var superseded = await store.SupersedeOpenAsync(email, now, cancellationToken);
        var invitation = new AdminInvitation(Guid.NewGuid(), email, digest, actor.AdminId, now, now + AdminInvitation.Lifetime);
        store.Add(invitation);
        await store.FlushAsync(cancellationToken);

        foreach (var retired in superseded)
        {
            store.Add(audit.Create(BootstrapAuditAction.InvitationSuperseded, now, AuditActor.Administrator,
                AuditReason.InvitationSuperseded, actor.AdminId, retired.After.TargetId, retired.Before, retired.After));
        }

        store.Add(audit.Create(BootstrapAuditAction.InvitationIssued, now, AuditActor.Administrator,
            AuditReason.InvitationIssued, actor.AdminId, invitation.Id, after: invitation.AuditReferenceAt(now)));
        return invitation;
    }
}

public sealed record IssuedInvitation(Guid InvitationId, DateTimeOffset ExpiresAt);
