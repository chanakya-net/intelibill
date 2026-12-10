namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// The invitation mailer as a dispatched handler takes it. The mailer is a singleton, which Wolverine would resolve once
/// into the generated handler class; registered scoped, this wrapper is located from the message's scope.
/// </summary>
public sealed record AdminInvitationMail(IAdminInvitationMailer Mailer);
