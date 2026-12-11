namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>An invitation acceptance as submitted: invitation token, email and password, each possibly absent.</summary>
public sealed record AcceptAdminInvitationCommand(string? InvitationToken, string? Email, string? Password)
{
    /// <summary>The token and password are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(AcceptAdminInvitationCommand);
}
