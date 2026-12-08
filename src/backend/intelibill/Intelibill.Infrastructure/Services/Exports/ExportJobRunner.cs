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
    IOptions<FileStorageOptions> storageOptions)
{
    private const int BufferSize = 65536;

    public int ExportRetentionHours => storageOptions.Value.ExportRetentionHours;

    public async Task<ErrorOr<ExportJobUploadedArtifact>> ProduceAndUploadAsync(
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
        if (job is null || job.State != ExportJobState.Running)
        {
            return;
        }

        var role = await shopRepository.GetActiveRoleAsync(job.RequestedBy, shopId, cancellationToken);
        if (role is not (ShopRole.Owner or ShopRole.Manager))
        {
            await FailAndNotifyAsync(
                job,
                Errors.ExportJob.RequesterNoLongerAuthorised.Code,
                Errors.ExportJob.RequesterNoLongerAuthorised.Description,
                cancellationToken);
            return;
        }

        await ExecuteProducerAsync(job, cancellationToken);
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
            .Select(row => new ClaimedJobHeader(row.RequestedBy))
            .SingleOrDefaultAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return header;
    }

    private async Task ExecuteProducerAsync(ExportJob job, CancellationToken cancellationToken)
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
            var result = await artifactWriter.ProduceAndUploadAsync(context, cancellationToken);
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
            throw;
        }
        catch (Exception ex)
        {
            LogExecutionFailure(logger, job.Id, job.ShopId, job.Kind, ex.GetType().Name);
            await HandleUnexpectedFailureAsync(job, cancellationToken);
        }
    }

    private async Task HandleUnexpectedFailureAsync(ExportJob job, CancellationToken cancellationToken)
    {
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

    private sealed record ClaimedJobHeader(Guid RequestedBy);
}
