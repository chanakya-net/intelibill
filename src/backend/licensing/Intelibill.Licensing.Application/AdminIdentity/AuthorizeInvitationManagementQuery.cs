namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>Whether <paramref name="Actor"/> may manage invitations now, and the provider origin they are bound to.</summary>
public sealed record AuthorizeInvitationManagementQuery(ProviderActor Actor)
{
    /// <summary>The actor's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(AuthorizeInvitationManagementQuery);
}
