using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.GstCataloguePreparation;

[LicenceAction(LicenceAction.InternalService)]
internal sealed partial class GstCatalogueScanWorker(
    IServiceScopeFactory scopeFactory,
    IGstCatalogueScanSignal wakeupQueue,
    IOptions<GstCatalogueScanOptions> options,
    ILogger<GstCatalogueScanWorker> logger) : BackgroundService
{
    private readonly SemaphoreSlim _slots = new(options.Value.MaxConcurrentScans, options.Value.MaxConcurrentScans);
    private readonly HashSet<Task> _inFlight = [];
    private readonly object _inFlightLock = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await DrainAvailableScansAsync(stoppingToken);
                await WaitForNextSignalAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Expected during graceful host shutdown.
        }
        finally
        {
            Task[] running;
            lock (_inFlightLock)
            {
                running = [.. _inFlight];
            }

            if (running.Length > 0)
            {
                try
                {
                    await Task.WhenAll(running);
                }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
                catch
#pragma warning restore CA1031
                {
                    // Individual scan exceptions are already logged by RunClaimedAsync.
                }
            }
        }
    }

    private async Task DrainAvailableScansAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await _slots.WaitAsync(stoppingToken);
            ClaimedGstCatalogueScan? claimed;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var claimer = scope.ServiceProvider.GetRequiredService<GstCatalogueScanClaimer>();
                claimed = await claimer.TryClaimNextAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _slots.Release();
                return;
            }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _slots.Release();
                LogClaimFailure(logger, ex);
                return;
            }

            if (claimed is null)
            {
                _slots.Release();
                return;
            }

            var task = Task.Run(() => RunClaimedAsync(claimed, stoppingToken), CancellationToken.None);
            lock (_inFlightLock)
            {
                _inFlight.Add(task);
            }

            _ = task.ContinueWith(
                completed =>
                {
                    lock (_inFlightLock)
                    {
                        _inFlight.Remove(completed);
                    }
                },
                TaskScheduler.Default);
        }
    }

    private async Task RunClaimedAsync(ClaimedGstCatalogueScan claimed, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var runner = scope.ServiceProvider.GetRequiredService<GstCatalogueScanRunner>();
            await runner.RunAsync(claimed, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Runner handles returning scan to queue.
        }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogExecutionFailure(logger, claimed.ScanId, ex);
        }
        finally
        {
            _slots.Release();
            wakeupQueue.Signal();
        }
    }

    private async Task WaitForNextSignalAsync(CancellationToken stoppingToken)
    {
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        delayCts.CancelAfter(TimeSpan.FromSeconds(options.Value.FallbackSweepSeconds));
        try
        {
            await wakeupQueue.WaitAsync(delayCts.Token);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // Periodic fallback sweep elapsed.
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to claim pending GST catalogue scan.")]
    private static partial void LogClaimFailure(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled failure while running GST catalogue scan {ScanId}.")]
    private static partial void LogExecutionFailure(ILogger logger, Guid scanId, Exception exception);
}
