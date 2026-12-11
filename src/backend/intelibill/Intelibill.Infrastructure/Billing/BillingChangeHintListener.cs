using System.Diagnostics;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Billing;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Delivery;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Billing;

/// <summary>
/// Holds this replica's one connection to Licensing for billing change hints. The connect request carries a signed
/// service assertion, so the connection costs one signature however many billing pages are open. While it is down,
/// <see cref="BillingChangeSignals.Connected"/> is false and streams poll as before.
/// </summary>
[LicenceAction(LicenceAction.InternalService)]
internal sealed partial class BillingChangeHintListener(
    IServiceScopeFactory scopes,
    IHttpMessageHandlerFactory handlers,
    BillingChangeSignals signals,
    IOptions<BillingChangeHintOptions> options,
    ILogger<BillingChangeHintListener> logger) : BackgroundService
{
    // A connection is replaced before long, so a retired signing key cannot keep one open indefinitely.
    private static readonly TimeSpan MaximumAge = TimeSpan.FromHours(4);
    private static readonly TimeSpan SettledAfter = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            failures = await ListenOnceAsync(stoppingToken) ? 0 : Math.Min(failures + 1, 8);
            // One second after a settled connection ends; otherwise 2, 4, ... up to 256 seconds.
            await Task.Delay(TimeSpan.FromSeconds(1 << failures), stoppingToken);
        }
    }

    /// <summary>True when the connection stayed up long enough to count as working.</summary>
    private async Task<bool> ListenOnceAsync(CancellationToken ct)
    {
        try
        {
            await using var connection = await BuildAsync(ct);
            if (connection is null)
            {
                return false;
            }

            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            connection.Closed += _ =>
            {
                closed.TrySetResult();
                return Task.CompletedTask;
            };
            connection.On<BillingChangeHintV1>(BillingChangeHintV1.Method, Publish);
            await connection.StartAsync(ct);
            return await HoldAsync(closed.Task, ct);
        }
        // Hints only spare polling. No failure here may stop the host, so every cause falls back to polling.
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            LogUnavailable(logger, error.GetType().Name);
            return false;
        }
    }

    private async Task<bool> HoldAsync(Task closed, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        signals.SetConnected(true);
        try
        {
            await Task.WhenAny(closed, Task.Delay(MaximumAge, ct));
            ct.ThrowIfCancellationRequested();
            return Stopwatch.GetElapsedTime(started) >= SettledAfter;
        }
        finally
        {
            signals.SetConnected(false);
        }
    }

    private async Task<HubConnection?> BuildAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var transport = scope.ServiceProvider.GetRequiredService<MerchantEntitlementTransport>();
        if (transport.Origin is not { } origin || await transport.SignAsync(BillingChangeHintV1.Path, [], ct) is not { } assertion)
        {
            return null;
        }

        return new HubConnectionBuilder()
            .WithUrl(new Uri(origin, BillingChangeHintV1.Path), http =>
            {
                http.Headers["Authorization"] = "Bearer " + assertion;
                http.HttpMessageHandlerFactory = _ => handlers.CreateHandler(LeasedHttpDeliveryPump.ClientName);
                if (Enum.TryParse<HttpTransportType>(options.Value.Transports, ignoreCase: true, out var allowed))
                {
                    http.Transports = allowed;
                }
            })
            .Build();
    }

    private void Publish(BillingChangeHintV1 hint) =>
        signals.Publish(new BillingChangeSignal(hint.Accounts ?? [], hint.Actors ?? [], hint.Catalogue, hint.Everything));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Billing change hints unavailable ({Cause}); billing streams poll meanwhile.")]
    private static partial void LogUnavailable(ILogger logger, string cause);
}
