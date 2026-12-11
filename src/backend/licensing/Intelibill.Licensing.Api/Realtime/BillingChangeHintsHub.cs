using System.Collections.Concurrent;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.AspNetCore.SignalR;

namespace Intelibill.Licensing.Api.Realtime;

/// <summary>
/// One connection per merchant replica, admitted by a signed service assertion on the connect request. It only
/// ever receives <see cref="BillingChangeHintV1"/>; a connection that fails the check is closed before it joins.
/// </summary>
internal sealed class BillingChangeHintsHub(LicensingEntitlementTransport transport, BillingChangeHintPublisher publisher) : Hub
{
    private const string Scheme = "Bearer ";

    public override async Task OnConnectedAsync()
    {
        var header = Context.GetHttpContext()?.Request.Headers.Authorization.ToString() ?? "";
        var token = header.StartsWith(Scheme, StringComparison.Ordinal) ? header[Scheme.Length..] : "";
        if (transport.Verify(BillingChangeHintV1.Path, token, []) is not { } proof || !publisher.Admit(proof))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, BillingChangeHintPublisher.Group);
        publisher.Joined(Context.ConnectionId);
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        publisher.Left(Context.ConnectionId);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Sends committed billing change scopes to the merchant replicas connected to this Licensing replica. The scopes
/// arrive from <c>BillingChangeHintRelay</c>, which hears commits from every replica.
/// </summary>
internal sealed class BillingChangeHintPublisher(IHubContext<BillingChangeHintsHub> hub, TimeProvider clock)
    : IBillingChangeHintPublisher
{
    internal const string Group = "merchant-services";
    private static readonly TimeSpan AssertionMemory = TimeSpan.FromMinutes(2);
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _admitted = new();
    private readonly ConcurrentDictionary<string, bool> _listeners = new(StringComparer.Ordinal);

    public bool HasListeners => !_listeners.IsEmpty;

    internal void Joined(string connection) => _listeners[connection] = true;

    internal void Left(string connection) => _listeners.TryRemove(connection, out _);

    public void Publish(BillingChangeHintV1 hint) =>
        _ = hub.Clients.Group(Group)
            .SendAsync(BillingChangeHintV1.Method, hint)
            .ContinueWith(
                static sent => _ = sent.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default);

    /// <summary>A connect assertion admits one connection; a replay is refused for longer than the assertion is valid.</summary>
    internal bool Admit(VerifiedServiceAssertion proof)
    {
        var now = clock.GetUtcNow();
        foreach (var (replayId, admittedAt) in _admitted)
        {
            if (now - admittedAt > AssertionMemory)
            {
                _admitted.TryRemove(replayId, out _);
            }
        }

        return _admitted.TryAdd(proof.ReplayId, now);
    }
}
