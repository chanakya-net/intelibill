using Intelibill.Application.Common.Licensing;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Audit;

[LicenceAction(LicenceAction.InternalService)]
internal sealed partial class AuditShipperWorker(
    IServiceScopeFactory scopes,
    IOptions<AuditOptions> options,
    TimeProvider clock,
    ILogger<AuditShipperWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(1, options.Value.ShipIntervalMinutes));
        using var timer = new PeriodicTimer(interval, clock);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var now = clock.GetUtcNow();
            await RunShipperTickAsync(now, stoppingToken);
            await RunIdentityShipperTickAsync(now, stoppingToken);
        }
    }

    private async Task RunShipperTickAsync(DateTimeOffset now, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var shipper = scope.ServiceProvider.GetRequiredService<AuditShipper>();
            await shipper.ShipPendingAsync(now, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Worker is stopping.
        }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogShipperFailure(logger, ex.GetType().Name);
        }
    }

    private async Task RunIdentityShipperTickAsync(DateTimeOffset now, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var identityShipper = scope.ServiceProvider.GetRequiredService<IdentityAuditShipper>();
            await identityShipper.ShipPendingAsync(now, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Worker is stopping.
        }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogIdentityShipperFailure(logger, ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Audit shipper tick failed ({Cause}).")]
    private static partial void LogShipperFailure(ILogger logger, string cause);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Identity audit shipper tick failed ({Cause}).")]
    private static partial void LogIdentityShipperFailure(ILogger logger, string cause);
}
