using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Exports;

/// <summary>The claim a worker holds: the job and the attempt number its claim recorded.</summary>
internal sealed record ExportJobLease(Guid ShopId, Guid JobId, int Attempt);

/// <summary>
/// Keeps a claimed job's lease alive while long work runs, so no other replica's sweep reclaims a job
/// that is still producing. Each renewal is its own short operation in its own DI scope and DbContext,
/// because the runner's context is busy with the producer's reads.
/// </summary>
internal sealed partial class ExportJobLeaseKeeper(
    IServiceScopeFactory scopes,
    IOptions<ExportJobOptions> options,
    TimeProvider clock,
    ILogger<ExportJobLeaseKeeper> logger)
{
    /// <summary>
    /// Runs <paramref name="work"/> while the lease is renewed every third of its duration. The work's token
    /// is cancelled if the lease is lost. Renewal has stopped when this returns, so the caller can write the
    /// job row without racing a renewal that would change its row version.
    /// </summary>
    public async Task<T> RunWhileLeasedAsync<T>(
        ExportJobLease lease,
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        using var leaseLost = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var stopRenewal = new CancellationTokenSource();
        var renewal = RenewUntilStoppedAsync(lease, leaseLost, stopRenewal.Token);
        try
        {
            return await work(leaseLost.Token);
        }
        finally
        {
            await stopRenewal.CancelAsync();
            await renewal;
        }
    }

    /// <summary>
    /// Extends the lease only while the job is still running under this claim's attempt. Returns false when
    /// another worker reclaimed the job or it left the running state.
    /// </summary>
    public async Task<bool> TryRenewAsync(ExportJobLease lease, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var tenantScope = scope.ServiceProvider.GetRequiredService<ITenantWriteScope>();
        var now = clock.GetUtcNow();
        var leaseExpiresAt = now.AddSeconds(options.Value.LeaseDurationSeconds);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await tenantScope.EnterAsync(lease.ShopId, cancellationToken);
        var renewed = await db.ExportJobs
            .Where(job =>
                job.ShopId == lease.ShopId
                && job.Id == lease.JobId
                && job.State == ExportJobState.Running
                && job.AttemptCount == lease.Attempt)
            .ExecuteUpdateAsync(
                updates => updates
                    .SetProperty(job => job.LeaseExpiresAt, leaseExpiresAt)
                    .SetProperty(job => job.UpdatedAt, now),
                cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return renewed == 1;
    }

    private async Task RenewUntilStoppedAsync(
        ExportJobLease lease,
        CancellationTokenSource leaseLost,
        CancellationToken stopToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, options.Value.LeaseDurationSeconds / 3));
        while (!stopToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, clock, stopToken);
                if (await TryRenewAsync(lease, stopToken))
                {
                    continue;
                }

                LogLeaseLost(logger, lease.JobId, lease.ShopId, lease.Attempt);
                await leaseLost.CancelAsync();
                return;
            }
            catch (OperationCanceledException) when (stopToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                // A transient database failure must not stop the export: the lease still has two
                // thirds of its duration left, so the next tick can renew it.
                LogRenewalFailure(logger, lease.JobId, lease.ShopId, ex.GetType().Name);
            }
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Export job {JobId} in shop {ShopId} lost its lease for attempt {Attempt}; stopping this run.")]
    private static partial void LogLeaseLost(ILogger logger, Guid jobId, Guid shopId, int attempt);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Renewing the lease of export job {JobId} in shop {ShopId} failed ({Cause}).")]
    private static partial void LogRenewalFailure(ILogger logger, Guid jobId, Guid shopId, string cause);
}
