using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Runtime.CompilerServices;
using ErrorOr;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Billing;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace Intelibill.Api.Hubs;

[Authorize]
public sealed class BillingUpdatesHub(
    BillingStreamSeats seats,
    IServiceScopeFactory scopes,
    BillingChangeSignals signals,
    IOptions<BillingChangeHintOptions> hints) : Hub
{
    public async IAsyncEnumerable<BillingChangeStampsV1> WatchBilling(
        Guid? account,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (account == Guid.Empty || SessionClaims.TryRead(Context.User) is not { } session ||
            !long.TryParse(Context.User?.FindFirst(JwtRegisteredClaimNames.Exp)?.Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out var expiry))
        {
            throw new HubException("Billing.SessionInvalid");
        }

        using var seat = seats.Enter(session.UserId, Context.ConnectionId);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(Context.ConnectionAborted, cancellationToken);
        var caller = new MerchantBillingCaller(session, expiry);
        BillingChangeStampsV1? last = null;
        while (!lifetime.IsCancellationRequested)
        {
            // Taken before the read, so a change Licensing commits while it runs still ends the wait below.
            var position = signals.Current;
            ErrorOr<BillingChangeStampsV1> current;
            await using (var scope = scopes.CreateAsyncScope())
            {
                var billing = scope.ServiceProvider.GetRequiredService<IMerchantBillingChanges>();
                current = await billing.ReadStampsAsync(caller, account, lifetime.Token);
            }
            if (current.IsError && current.FirstError.Type is ErrorType.Forbidden or ErrorType.Unauthorized or ErrorType.NotFound)
            {
                throw new HubException("Billing.AccessDenied");
            }

            if (!current.IsError && last != current.Value)
            {
                last = current.Value;
                yield return last;
            }
            await BillingChangeSignals.WaitAsync(position, account, session.UserId, NextReadIn(current.IsError), lifetime.Token);
        }
    }

    // Each read is a signed call to Licensing. While Licensing announces changes the stream only rereads as a
    // safety net; without that connection it polls.
    private TimeSpan NextReadIn(bool failed)
    {
        if (failed)
        {
            return TimeSpan.FromSeconds(5);
        }

        return signals.Connected ? hints.Value.IdleRecheck : TimeSpan.FromSeconds(2);
    }
}

/// <summary>Bounds concurrent signed observations per actor and merchant instance. Cancelling a stream releases its seat.</summary>
public sealed class BillingStreamSeats
{
    private readonly Dictionary<string, Guid> connections = [];

    internal IDisposable Enter(Guid user, string connection)
    {
        lock (connections)
        {
            if (connections.Count >= 256 || connections.Values.Count(value => value == user) >= 6 ||
                !connections.TryAdd(connection, user))
            {
                throw new HubException("Billing.SubscriptionLimit");
            }
        }
        return new Lease(this, connection);
    }

    private sealed class Lease(BillingStreamSeats seats, string connection) : IDisposable
    {
        public void Dispose()
        {
            lock (seats.connections)
            {
                seats.connections.Remove(connection);
            }
        }
    }
}
