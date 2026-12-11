namespace Intelibill.Licensing.Application.Bootstrap;

/// <summary>
/// The setup page context for a request that arrived on <paramref name="RequestAuthority"/>; loopback HTTP origins
/// count only where the environment allows them.
/// </summary>
public sealed record ReadBootstrapContextQuery(string? RequestAuthority, bool AllowsLoopbackHttp)
{
    public override string ToString() => nameof(ReadBootstrapContextQuery);
}

/// <summary>The setup page's offer; <paramref name="AdminOrigin"/> is set only when the host matches.</summary>
public sealed record BootstrapContextView(bool HostMatches, bool Available, bool CanResume, string? AdminOrigin)
{
    public static BootstrapContextView Unmatched { get; } = new(HostMatches: false, Available: false, CanResume: false, null);
}
