namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>Renews a provider session with the refresh credential the browser presented, if any.</summary>
public sealed record RefreshAdminSessionCommand(string? RefreshCredential)
{
    /// <summary>The credential is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RefreshAdminSessionCommand);
}
