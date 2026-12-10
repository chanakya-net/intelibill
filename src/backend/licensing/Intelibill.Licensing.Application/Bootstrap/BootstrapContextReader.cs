namespace Intelibill.Licensing.Application.Bootstrap;

/// <summary>
/// What the setup page may offer: nothing unless the request arrived on the prepared origin's authority; otherwise
/// whether the prepared setup is still open and whether a pending owner can resume enrollment.
/// </summary>
public sealed class BootstrapContextReader(IBootstrapStore store, TimeProvider clock)
{
    public async Task<BootstrapContextView> ReadAsync(string? requestAuthority, bool allowsLoopbackHttp,
        CancellationToken cancellationToken)
    {
        var state = await store.ReadAsync(cancellationToken);
        if (!BootstrapValidation.MatchesAuthority(state.AdminOrigin, requestAuthority, allowsLoopbackHttp))
            return BootstrapContextView.Unmatched;

        var available = state.IsAvailable(clock.GetUtcNow());
        var canResume = state.OwnerId is { } owner
            && await store.FindPendingOwnerAsync(owner, cancellationToken) is not null;
        return new BootstrapContextView(HostMatches: true, available, canResume, state.AdminOrigin);
    }
}

/// <summary>The setup page's offer; <paramref name="AdminOrigin"/> is set only when the host matches.</summary>
public sealed record BootstrapContextView(bool HostMatches, bool Available, bool CanResume, string? AdminOrigin)
{
    public static BootstrapContextView Unmatched { get; } = new(HostMatches: false, Available: false, CanResume: false, null);
}
