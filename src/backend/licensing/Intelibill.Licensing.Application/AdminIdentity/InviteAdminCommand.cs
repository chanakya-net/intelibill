namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary><paramref name="Actor"/> invites the submitted email address (absent when the body gave none).</summary>
public sealed record InviteAdminCommand(ProviderActor Actor, string? Email)
{
    /// <summary>The address and session are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(InviteAdminCommand);
}
