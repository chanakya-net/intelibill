using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Unit.Tests.Entities;

public sealed class ExportJobTests
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly string ValidSha256 = new('a', 64);

    [Fact]
    public void Queue_CreatesQueuedJobWithTrimmedOperationKey()
    {
        var job = ExportJob.Queue(ShopId, ExportJobKind.Sales, "  op-1  ", "{}", UserId, Now);

        Assert.Equal(ShopId, job.ShopId);
        Assert.Equal(ExportJobKind.Sales, job.Kind);
        Assert.Equal(ExportJobState.Queued, job.State);
        Assert.Equal("op-1", job.OperationKey);
        Assert.Equal(UserId, job.RequestedBy);
        Assert.Equal(0, job.AttemptCount);
        Assert.Equal(Now, job.CreatedAt);
        Assert.False(job.CanDownloadAt(Now));
    }

    [Fact]
    public void Queue_RejectsInvalidInputs()
    {
        Assert.Throws<ArgumentException>(() => ExportJob.Queue(Guid.Empty, ExportJobKind.Sales, "op", "{}", UserId, Now));
        Assert.Throws<ArgumentException>(() => ExportJob.Queue(ShopId, ExportJobKind.Sales, "op", "{}", Guid.Empty, Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => ExportJob.Queue(ShopId, (ExportJobKind)99, "op", "{}", UserId, Now));
        Assert.Throws<ArgumentException>(() => ExportJob.Queue(ShopId, ExportJobKind.Sales, "   ", "{}", UserId, Now));
        Assert.Throws<ArgumentException>(() =>
            ExportJob.Queue(ShopId, ExportJobKind.Sales, new string('k', 129), "{}", UserId, Now));
    }

    [Fact]
    public void TryClaim_TransitionsQueuedAndExpiredLeaseUpToMaxAttempts()
    {
        var job = ExportJob.Queue(ShopId, ExportJobKind.Sales, "op-claim", "{}", UserId, Now);
        var lease1 = Now.AddMinutes(5);

        Assert.True(job.TryClaim(Now, lease1, maxAttempts: 2));
        Assert.Equal(ExportJobState.Running, job.State);
        Assert.Equal(1, job.AttemptCount);
        Assert.Equal(Now, job.StartedAt);
        Assert.Equal(lease1, job.LeaseExpiresAt);

        // Active lease cannot be claimed again.
        Assert.False(job.TryClaim(Now.AddMinutes(2), Now.AddMinutes(7), maxAttempts: 2));

        // Expired lease can be reclaimed for attempt 2.
        var reclaimAt = lease1.AddSeconds(1);
        var lease2 = reclaimAt.AddMinutes(5);
        Assert.True(job.TryClaim(reclaimAt, lease2, maxAttempts: 2));
        Assert.Equal(2, job.AttemptCount);
        Assert.Equal(Now, job.StartedAt);

        // Exhausted attempts cannot be reclaimed, and exhaustion helper detects it.
        var afterLease2 = lease2.AddSeconds(1);
        Assert.False(job.TryClaim(afterLease2, afterLease2.AddMinutes(5), maxAttempts: 2));
        Assert.True(job.HasExpiredLeaseWithExhaustedAttempts(afterLease2, maxAttempts: 2));
    }

    [Fact]
    public void Complete_AndMarkExpired_EnforceLifecycleAndDownloadability()
    {
        var job = ExportJob.Queue(ShopId, ExportJobKind.Gstr1, "op-complete", "{}", UserId, Now);
        Assert.Throws<InvalidOperationException>(() =>
            job.Complete("exports/a/b", "file.json", "application/json", 10, ValidSha256, null, Now, Now.AddHours(1)));

        Assert.True(job.TryClaim(Now, Now.AddMinutes(5), maxAttempts: 2));
        var completedAt = Now.AddSeconds(10);
        var expiresAt = completedAt.AddHours(168);

        job.Complete(
            $"exports/{ShopId:N}/{job.Id:N}",
            "gstr1.json",
            "application/json",
            42,
            ValidSha256.ToUpperInvariant(),
            "{\"gstFiguresHash\":\"abc\"}",
            completedAt,
            expiresAt);

        Assert.Equal(ExportJobState.Completed, job.State);
        Assert.Equal(ValidSha256, job.ContentSha256);
        Assert.Null(job.LeaseExpiresAt);
        Assert.True(job.CanDownloadAt(completedAt.AddHours(1)));
        Assert.False(job.CanDownloadAt(expiresAt));

        job.MarkExpired(expiresAt.AddMinutes(1));
        Assert.Equal(ExportJobState.Expired, job.State);
        Assert.Null(job.StorageKey);
        Assert.False(job.CanDownloadAt(completedAt));
    }

    [Fact]
    public void Fail_AndRequeueForRetry_TransitionSafely()
    {
        var job = ExportJob.Queue(ShopId, ExportJobKind.Tally, "op-retry", "{}", UserId, Now);
        Assert.True(job.TryClaim(Now, Now.AddMinutes(5), maxAttempts: 2));

        job.RequeueForRetry(Now.AddSeconds(5));
        Assert.Equal(ExportJobState.Queued, job.State);
        Assert.Null(job.LeaseExpiresAt);

        job.Fail("ExportJob.ExecutionFailed", "Failed safely", Now.AddSeconds(10));
        Assert.Equal(ExportJobState.Failed, job.State);
        Assert.Equal("ExportJob.ExecutionFailed", job.ErrorCode);
        Assert.Throws<InvalidOperationException>(() => job.MarkExpired(Now.AddSeconds(20)));
    }

    [Fact]
    public void ReleaseClaim_ReturnsRunningJobToQueueAndGivesBackTheAttempt()
    {
        var job = ExportJob.Queue(ShopId, ExportJobKind.Sales, "op-release", "{}", UserId, Now);
        Assert.Throws<InvalidOperationException>(() => job.ReleaseClaim(Now));
        Assert.True(job.TryClaim(Now, Now.AddMinutes(5), maxAttempts: 2));

        job.ReleaseClaim(Now.AddSeconds(30));

        Assert.Equal(ExportJobState.Queued, job.State);
        Assert.Equal(0, job.AttemptCount);
        Assert.Null(job.LeaseExpiresAt);
        Assert.Equal(Now.AddSeconds(30), job.UpdatedAt);
        Assert.True(job.TryClaim(Now.AddMinutes(1), Now.AddMinutes(6), maxAttempts: 1));
    }

    [Fact]
    public void TallyExportBatch_StoreInFileStore_ClearsLegacyBytesAndCanBeCleared()
    {
        var batch = new TallyExportBatch
        {
            Id = Guid.NewGuid(),
            ShopId = ShopId,
        };
        batch.StoreContent([1, 2, 3]);

        batch.StoreInFileStore($"tally-batches/{ShopId:N}/{batch.Id:N}");
        Assert.NotNull(batch.StorageKey);
        Assert.Null(batch.Content);

        batch.ClearStoredFile();
        Assert.Null(batch.StorageKey);
        Assert.Null(batch.Content);
    }
}
