using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Application.AdminIdentities;
using Microsoft.AspNetCore.SignalR;

namespace Intelibill.Licensing.Api.Realtime;

/// <summary>A socket observes only its own authorized revision. Snapshot contents remain on the bounded HTTP read.</summary>
internal abstract class AdminLiveHub(AdminSignInHttp http, IServiceScopeFactory scopes) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var context = Context.GetHttpContext();
        if (context is null || await http.ReadOriginAsync(context) is not { } origin ||
            !string.Equals(context.Request.Headers.Origin, origin, StringComparison.Ordinal))
        {
            Context.Abort();
            return;
        }
        await base.OnConnectedAsync();
    }

    public async Task Subscribe(Guid sessionId)
    {
        var caller = Context.User is { } user ? ProviderSessions.ReadCaller(user) : null;
        if (caller is null || caller.SessionId != sessionId)
        {
            Context.Abort();
            return;
        }

        try
        {
            await ObserveAsync(caller);
        }
        finally
        {
            // A failed database connection must terminate the socket so its client reconnects and catches up.
            Context.Abort();
        }
    }

    private async Task ObserveAsync(AdminSessionCaller caller)
    {
        long? previous = null;
        var ct = Context.ConnectionAborted;
        // A new connection always gets an initial invalidation, including after a replica or network change.
        // SignalR serializes invocations on this connection. Only open live views read the cursor.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        do
        {
            await using var scope = scopes.CreateAsyncScope();
            var result = await ReadRevisionAsync(scope.ServiceProvider, caller, ct);
            if (result.IsError)
            {
                if (result.FirstError.Type is ErrorType.Unauthorized or ErrorType.Forbidden)
                {
                    await Clients.Caller.SendAsync("AccessEnded", result.FirstError.Type == ErrorType.Forbidden ? "grant" : "session", ct);
                }

                return;
            }
            if (previous != result.Value)
            {
                await Clients.Caller.SendAsync("Changed", ct);
                previous = result.Value;
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    protected abstract Task<ErrorOr<long>> ReadRevisionAsync(IServiceProvider services, AdminSessionCaller caller, CancellationToken ct);
}
