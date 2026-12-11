using System.Security.Cryptography;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Storage;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Exports;

internal sealed record ExportJobUploadedArtifact(
    string StorageKey,
    string FileName,
    string ContentType,
    long SizeBytes,
    string ContentSha256,
    string? ResultMetadataJson);

internal sealed class ExportJobTempArtifactWriter(
    IEnumerable<IExportStreamingProducer> producers,
    ITenantFileStore fileStore,
    IOptions<FileStorageOptions> storageOptions,
    ExportJobLeaseKeeper leaseKeeper)
{
    private const int BufferSize = 65536;

    public int ExportRetentionHours => storageOptions.Value.ExportRetentionHours;

    /// <summary>
    /// Produces and uploads the artifact while the claim's lease is kept alive. Renewal has stopped when
    /// this returns, so the caller can record the outcome on the job row.
    /// </summary>
    public Task<ErrorOr<ExportJobUploadedArtifact>> ProduceAndUploadAsync(
        ExportJobExecutionContext context,
        ExportJobLease lease,
        CancellationToken cancellationToken) =>
        leaseKeeper.RunWhileLeasedAsync(
            lease,
            leasedToken => ProduceAndUploadUnderLeaseAsync(context, leasedToken),
            cancellationToken);

    private async Task<ErrorOr<ExportJobUploadedArtifact>> ProduceAndUploadUnderLeaseAsync(
        ExportJobExecutionContext context,
        CancellationToken cancellationToken)
    {
        var producer = producers.FirstOrDefault(candidate => candidate.Kind == context.Kind);
        if (producer is null)
        {
            return Errors.ExportJob.UnsupportedKind;
        }

        var tempDirectory = storageOptions.Value.ResolveTempDirectory();
        Directory.CreateDirectory(tempDirectory);
        var tempPath = Path.Combine(tempDirectory, $"{context.JobId:N}-{Guid.NewGuid():N}.tmp");

        try
        {
            await using var tempStream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.None,
                BufferSize,
                FileOptions.Asynchronous);

            var produced = await producer.ProduceAsync(context, tempStream, cancellationToken);
            if (produced.IsError)
            {
                return produced.Errors;
            }

            await tempStream.FlushAsync(cancellationToken);
            var sizeBytes = tempStream.Length;
            tempStream.Position = 0;

            var hashBytes = await SHA256.HashDataAsync(tempStream, cancellationToken);
            var contentSha256 = Convert.ToHexStringLower(hashBytes);
            tempStream.Position = 0;

            var storageKey = TenantFileKeys.ExportJob(context.ShopId, context.JobId);
            var artifact = produced.Value;
            await fileStore.WriteAsync(
                context.ShopId,
                storageKey,
                tempStream,
                artifact.ContentType,
                cancellationToken);

            return new ExportJobUploadedArtifact(
                storageKey,
                artifact.FileName,
                artifact.ContentType,
                sizeBytes,
                contentSha256,
                artifact.ResultMetadataJson);
        }
        finally
        {
            TryDeleteTempFile(tempPath);
        }
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal sealed partial class ExportJobRunner(
    ApplicationDbContext db,
    ITenantWriteScope tenantScope,
    IWorkerSessionScope workerSessionScope,
    IShopRepository shopRepository,
    ExportJobTempArtifactWriter artifactWriter,
    IShopUpdatesNotifier notifier,
    IExportJobWakeupSignal wakeupSignal,
    IOptions<ExportJobOptions> jobOptions,
    TimeProvider clock,
    ILogger<ExportJobRunner> logger) : IExportJobRunner
{
    private static readonly TimeSpan ShutdownReleaseBudget = TimeSpan.FromSeconds(5);

    public async Task RunClaimedJobAsync(
        Guid shopId,
        Guid jobId,
        CancellationToken cancellationToken)
    {
        var header = await ReadClaimedHeaderAsync(shopId, jobId, cancellationToken);
        if (header is null)
        {
            return;
        }

        // Enter the single-use worker RLS context before any producer runs so every EF read
        // and inner REPEATABLE READ snapshot sets app.active_shop_id and app.current_user_id.
        workerSessionScope.Enter(header.RequestedBy, shopId);

        var job = await db.ExportJobs
            .SingleOrDefaultAsync(row => row.ShopId == shopId && row.Id == jobId, cancellationToken);
        if (job is null || job.State != ExportJobState.Running || job.AttemptCount != header.AttemptCount)
        {
            return;
        }

        var role = await shopRepository.GetActiveRoleAsync(job.RequestedBy, shopId, cancellationToken);
        var isAuthorized = job.Kind == ExportJobKind.AuditSearch
            ? role == ShopRole.Owner
            : role is ShopRole.Owner or ShopRole.Manager;
        if (!isAuthorized)
        {
            await FailAndNotifyAsync(
                job,
                Errors.ExportJob.RequesterNoLongerAuthorised.Code,
                Errors.ExportJob.RequesterNoLongerAuthorised.Description,
                cancellationToken);
            return;
        }

        await ExecuteProducerAsync(job, new ExportJobLease(shopId, jobId, header.AttemptCount), cancellationToken);
    }

    private async Task<ClaimedJobHeader?> ReadClaimedHeaderAsync(
        Guid shopId,
        Guid jobId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await tenantScope.EnterAsync(shopId, cancellationToken);

        var header = await db.ExportJobs.AsNoTracking()
            .Where(row => row.ShopId == shopId && row.Id == jobId && row.State == ExportJobState.Running)
            .Select(row => new ClaimedJobHeader(row.RequestedBy, row.AttemptCount))
            .SingleOrDefaultAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return header;
    }

    private async Task ExecuteProducerAsync(ExportJob job, ExportJobLease lease, CancellationToken cancellationToken)
    {
        var context = new ExportJobExecutionContext(
            job.Id,
            job.ShopId,
            job.RequestedBy,
            job.Kind,
            job.ParametersJson,
            job.CreatedAt);

        try
        {
            var result = await artifactWriter.ProduceAndUploadAsync(context, lease, cancellationToken);
            // The lease renewals changed the row version; reload it and give up if another worker
            // reclaimed the job, so this run never overwrites the newer claim.
            if (!await ReloadIfStillClaimedAsync(job, lease, cancellationToken))
            {
                LogClaimSuperseded(logger, job.Id, job.ShopId, lease.Attempt);
                return;
            }

            if (result.IsError)
            {
                var firstError = result.FirstError;
                await FailAndNotifyAsync(job, firstError.Code, firstError.Description, cancellationToken);
                return;
            }

            var uploaded = result.Value;
            var completedAt = clock.GetUtcNow();
            var expiresAt = completedAt.AddHours(artifactWriter.ExportRetentionHours);

            job.Complete(
                uploaded.StorageKey,
                uploaded.FileName,
                uploaded.ContentType,
                uploaded.SizeBytes,
                uploaded.ContentSha256,
                uploaded.ResultMetadataJson,
                completedAt,
                expiresAt);

            await db.SaveChangesAsync(cancellationToken);
            await NotifyCompletedBestEffortAsync(job.ShopId, job.Id, completedAt, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await ReleaseClaimForShutdownAsync(job, lease);
            throw;
        }
#pragma warning disable CA1031 // Preserve export failure handling for all provider exceptions.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogExecutionFailure(logger, job.Id, job.ShopId, job.Kind, ex.GetType().Name);
            await HandleUnexpectedFailureAsync(job, lease, cancellationToken);
        }
    }

    private async Task<bool> ReloadIfStillClaimedAsync(
        ExportJob job,
        ExportJobLease lease,
        CancellationToken cancellationToken)
    {
        var entry = db.Entry(job);
        await entry.ReloadAsync(cancellationToken);
        return entry.State != EntityState.Detached
            && job.State == ExportJobState.Running
            && job.AttemptCount == lease.Attempt;
    }

    private async Task ReleaseClaimForShutdownAsync(ExportJob job, ExportJobLease lease)
    {
        // The host is stopping, so the run's token is already cancelled; give the release its own short budget.
        using var budget = new CancellationTokenSource(ShutdownReleaseBudget, clock);
        try
        {
            if (!await ReloadIfStillClaimedAsync(job, lease, budget.Token))
            {
                return;
            }

            job.ReleaseClaim(clock.GetUtcNow());
            await db.SaveChangesAsync(budget.Token);
        }
#pragma warning disable CA1031 // Preserve export failure handling for all provider exceptions.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // The lease expires on its own; the next claim then retries the job.
            LogShutdownReleaseFailure(logger, job.Id, job.ShopId, ex.GetType().Name);
        }
    }

    private async Task HandleUnexpectedFailureAsync(
        ExportJob job,
        ExportJobLease lease,
        CancellationToken cancellationToken)
    {
        if (!await ReloadIfStillClaimedAsync(job, lease, cancellationToken))
        {
            LogClaimSuperseded(logger, job.Id, job.ShopId, lease.Attempt);
            return;
        }

        var now = clock.GetUtcNow();
        if (job.AttemptCount < jobOptions.Value.MaxAttempts)
        {
            job.RequeueForRetry(now);
            await db.SaveChangesAsync(cancellationToken);
            await wakeupSignal.NotifyQueuedAsync(job.ShopId, job.Id, cancellationToken);
            return;
        }

        await FailAndNotifyAsync(
            job,
            Errors.ExportJob.ExecutionFailed.Code,
            Errors.ExportJob.ExecutionFailed.Description,
            cancellationToken);
    }

    private async Task FailAndNotifyAsync(
        ExportJob job,
        string errorCode,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        var failedAt = clock.GetUtcNow();
        job.Fail(errorCode, errorMessage, failedAt);
        await db.SaveChangesAsync(cancellationToken);
        await NotifyCompletedBestEffortAsync(job.ShopId, job.Id, failedAt, cancellationToken);
    }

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
        Message = "Export job {JobId} in shop {ShopId} was reclaimed after attempt {Attempt}; leaving it to the new claim.")]
    private static partial void LogClaimSuperseded(ILogger logger, Guid jobId, Guid shopId, int attempt);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Returning export job {JobId} in shop {ShopId} to the queue at shutdown failed ({Cause}).")]
    private static partial void LogShutdownReleaseFailure(ILogger logger, Guid jobId, Guid shopId, string cause);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Export job {JobId} ({Kind}) in shop {ShopId} failed unexpectedly ({Cause}).")]
    private static partial void LogExecutionFailure(
        ILogger logger,
        Guid jobId,
        Guid shopId,
        ExportJobKind kind,
        string cause);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Failed to push ExportJobCompleted signal for job {JobId} in shop {ShopId} ({Cause}).")]
    private static partial void LogNotificationFailure(ILogger logger, Guid jobId, Guid shopId, string cause);

    private sealed record ClaimedJobHeader(Guid RequestedBy, int AttemptCount);
}
