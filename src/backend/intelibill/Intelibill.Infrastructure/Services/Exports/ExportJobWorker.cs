using System.Collections.Concurrent;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Exports;

[LicenceAction(LicenceAction.InternalService)]
internal sealed partial class ExportJobWorker(
    IServiceScopeFactory scopeFactory,
    ExportJobWakeupQueue wakeupQueue,
    IOptions<ExportJobOptions> options,
    TimeProvider clock,
    ILogger<ExportJobWorker> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<Task, byte> _inFlight = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var maxConcurrent = Math.Max(1, options.Value.MaxConcurrentJobs);
        var fallbackInterval = TimeSpan.FromSeconds(Math.Max(5, options.Value.FallbackSweepSeconds));
        using var concurrency = new SemaphoreSlim(maxConcurrent, maxConcurrent);
        var nextSweepAt = clock.GetUtcNow();

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await concurrency.WaitAsync(stoppingToken);
                var claimed = await TryClaimNextAsync(nextSweepAt, stoppingToken);
                if (claimed is { } job)
                {
                    StartExecutionTask(job.ShopId, job.JobId, concurrency, stoppingToken);
                    continue;
                }

                concurrency.Release();
                nextSweepAt = clock.GetUtcNow().Add(fallbackInterval);
                await WaitForWakeupOrFallbackAsync(fallbackInterval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }

        if (!_inFlight.IsEmpty)
        {
            await Task.WhenAll(_inFlight.Keys);
        }
    }

    private async Task<(Guid ShopId, Guid JobId)?> TryClaimNextAsync(
        DateTimeOffset nextSweepAt,
        CancellationToken stoppingToken)
    {
        try
        {
            while (wakeupQueue.Reader.TryRead(out var wakeup))
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var claimer = scope.ServiceProvider.GetRequiredService<ExportJobClaimer>();
                if (await claimer.TryClaimSpecificAsync(wakeup.ShopId, wakeup.JobId, stoppingToken))
                {
                    return wakeup;
                }
            }

            if (clock.GetUtcNow() < nextSweepAt)
            {
                return null;
            }

            await using var sweepScope = scopeFactory.CreateAsyncScope();
            var sweepClaimer = sweepScope.ServiceProvider.GetRequiredService<ExportJobClaimer>();
            return await sweepClaimer.ClaimNextAcrossShopsAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogClaimFailure(logger, ex.GetType().Name);
            return null;
        }
    }

    private void StartExecutionTask(
        Guid shopId,
        Guid jobId,
        SemaphoreSlim concurrency,
        CancellationToken stoppingToken)
    {
        Task? task = null;
        task = Task.Run(async () =>
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var runner = scope.ServiceProvider.GetRequiredService<IExportJobRunner>();
                await runner.RunClaimedJobAsync(shopId, jobId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogWorkerJobFailure(logger, jobId, shopId, ex.GetType().Name);
            }
            finally
            {
                concurrency.Release();
                if (task is not null)
                {
                    _inFlight.TryRemove(task, out _);
                }
            }
        }, CancellationToken.None);

        _inFlight.TryAdd(task, 0);
    }

    private async Task WaitForWakeupOrFallbackAsync(
        TimeSpan fallbackInterval,
        CancellationToken stoppingToken)
    {
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var wakeupTask = wakeupQueue.Reader.WaitToReadAsync(delayCts.Token).AsTask();
        var delayTask = Task.Delay(fallbackInterval, clock, delayCts.Token);

        await Task.WhenAny(wakeupTask, delayTask);
        await delayCts.CancelAsync();
        stoppingToken.ThrowIfCancellationRequested();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Export job claim sweep failed ({Cause}).")]
    private static partial void LogClaimFailure(ILogger logger, string cause);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Unhandled error running export job {JobId} in shop {ShopId} ({Cause}).")]
    private static partial void LogWorkerJobFailure(ILogger logger, Guid jobId, Guid shopId, string cause);
}
