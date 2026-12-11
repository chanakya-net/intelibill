namespace Intelibill.Licensing.Application.Bootstrap;

/// <summary>
/// What the setup page may offer: nothing unless the request arrived on the prepared origin's authority; otherwise
/// whether the prepared setup is still open and whether a pending owner can resume enrollment.
/// </summary>
public sealed class ReadBootstrapContextQueryHandler(IBootstrapStore store, ApplicationClock clock)
{
    public async Task<BootstrapContextView> Handle(ReadBootstrapContextQuery query, CancellationToken cancellationToken)
    {
        var (requestAuthority, allowsLoopbackHttp) = query;
        var state = await store.ReadAsync(cancellationToken);
        if (!BootstrapValidation.MatchesAuthority(state.AdminOrigin, requestAuthority, allowsLoopbackHttp))
        {
            return BootstrapContextView.Unmatched;
        }

        var available = state.IsAvailable(clock.Time.GetUtcNow());
        var canResume = state.OwnerId is { } owner
            && await store.FindPendingOwnerAsync(owner, cancellationToken) is not null;
        return new BootstrapContextView(HostMatches: true, available, canResume, state.AdminOrigin);
    }
}
