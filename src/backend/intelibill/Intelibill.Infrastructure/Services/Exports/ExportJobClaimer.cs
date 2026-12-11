using Intelibill.Shared.Web.Persistence;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Exports;

internal sealed partial class ExportJobClaimer(
    ApplicationDbContext db,
    ITenantWriteScope tenantScope,
    IShopUpdatesNotifier notifier,
    IOptions<ExportJobOptions> options,
    TimeProvider clock,
    ILogger<ExportJobClaimer> logger)
{
    // Matches the LIMIT of public.claimable_export_job_shops: a short page means the last page.
    private const int ShopPageSize = 100;

    public async Task<bool> TryClaimSpecificAsync(
        Guid shopId,
        Guid jobId,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var (claimed, failedExhausted) = await TryClaimInShopAsync(shopId, jobId, now, cancellationToken);
        if (failedExhausted)
        {
            await NotifyCompletedBestEffortAsync(shopId, jobId, now, cancellationToken);
        }

        return claimed;
    }

    public async Task<(Guid ShopId, Guid JobId)?> ClaimNextAcrossShopsAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var cursor = Guid.Empty;

        while (true)
        {
            var shops = await ReadClaimableShopPageAsync(now, cursor, cancellationToken);
            foreach (var shopId in shops)
            {
                var (claimedJobId, failedJobId) = await TryClaimOldestInShopAsync(shopId, now, cancellationToken);
                if (failedJobId is { } expiredId)
                {
                    await NotifyCompletedBestEffortAsync(shopId, expiredId, now, cancellationToken);
                }

                if (claimedJobId is { } claimedId)
                {
                    return (shopId, claimedId);
                }
            }

            if (shops.Count < ShopPageSize)
            {
                return null;
            }

            cursor = shops[^1];
        }
    }

    private async Task<(bool Claimed, bool FailedExhausted)> TryClaimInShopAsync(
        Guid shopId,
        Guid jobId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await tenantScope.EnterAsync(shopId, cancellationToken);

        var lockedId = await db
            .Set<Intelibill.Domain.Entities.ExportJob>()
            .Where(row => row.ShopId == shopId
            && row.Id == jobId)
            .ForUpdateSkipLocked()
            .Select(row => row.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (lockedId == Guid.Empty)
        {
            return (false, false);
        }

        var job = await db.ExportJobs
            .SingleOrDefaultAsync(row => row.ShopId == shopId && row.Id == lockedId, cancellationToken);
        if (job is null)
        {
            return (false, false);
        }

        return await ApplyClaimOrExhaustionAsync(job, now, transaction, cancellationToken);
    }

    private async Task<(Guid? ClaimedJobId, Guid? FailedJobId)> TryClaimOldestInShopAsync(
        Guid shopId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await tenantScope.EnterAsync(shopId, cancellationToken);

        var queued = (int)ExportJobState.Queued;
        var running = (int)ExportJobState.Running;
        var lockedId = await db
            .Set<Intelibill.Domain.Entities.ExportJob>()
            .Where(row => row.ShopId == shopId
            && ((int)row.State == queued
            || ((int)row.State == running
            && row.LeaseExpiresAt <= now)))
            .OrderBy(row => row.CreatedAt)
            .ThenBy(row => row.Id)
            .Take(1)
            .ForUpdateSkipLocked()
            .Select(row => row.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (lockedId == Guid.Empty)
        {
            return (null, null);
        }

        var job = await db.ExportJobs
            .SingleOrDefaultAsync(row => row.ShopId == shopId && row.Id == lockedId, cancellationToken);
        if (job is null)
        {
            return (null, null);
        }

        var (claimed, failedExhausted) = await ApplyClaimOrExhaustionAsync(job, now, transaction, cancellationToken);
        return (claimed ? job.Id : null, failedExhausted ? job.Id : null);
    }

    private async Task<(bool Claimed, bool FailedExhausted)> ApplyClaimOrExhaustionAsync(
        ExportJob job,
        DateTimeOffset now,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var leaseExpiresAt = now.AddSeconds(settings.LeaseDurationSeconds);

        if (job.TryClaim(now, leaseExpiresAt, settings.MaxAttempts))
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (true, false);
        }

        if (job.HasExpiredLeaseWithExhaustedAttempts(now, settings.MaxAttempts))
        {
            job.Fail(
                Errors.ExportJob.ExecutionFailed.Code,
                Errors.ExportJob.ExecutionFailed.Description,
                now);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (false, true);
        }

        return (false, false);
    }

    // Only shops with a queued job or an expired lease, so an idle sweep costs one query rather than
    // one transaction per shop. The lookup refuses callers that carry a shop or user context.
    private Task<List<Guid>> ReadClaimableShopPageAsync(
        DateTimeOffset now,
        Guid after,
        CancellationToken cancellationToken) =>
        db.Database
            .SqlQuery<Guid>($"SELECT shop_id AS \"Value\" FROM public.claimable_export_job_shops({now}, {after})")
            .ToListAsync(cancellationToken);

    private async Task NotifyCompletedBestEffortAsync(
        Guid shopId,
        Guid jobId,
        DateTimeOffset occurredOn,
        CancellationToken cancellationToken)
    {
        try
        {
            await notifier.NotifyShopUpdateAsync(
                "ExportJobCompleted",
                shopId,
                [jobId],
                occurredOn,
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogNotificationFailure(logger, jobId, shopId, ex.GetType().Name);
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Failed to push ExportJobCompleted signal for job {JobId} in shop {ShopId} ({Cause}).")]
    private static partial void LogNotificationFailure(ILogger logger, Guid jobId, Guid shopId, string cause);
}
