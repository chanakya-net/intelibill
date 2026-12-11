using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Entities;

public sealed class GstCatalogueScan : BaseEntity
{
    public Guid ShopId { get; private set; }
    public GstCatalogueScanStatus Status { get; private set; } = GstCatalogueScanStatus.Queued;
    public GstCatalogueScanTargetMode TargetMode { get; private set; }
    public int? TargetTaxProfileRevision { get; private set; }
    public TaxRegime TargetTaxRegime { get; private set; }
    public string? TargetGstin { get; private set; }
    public string TargetStateCode { get; private set; } = string.Empty;
    public DateOnly TargetEffectiveDate { get; private set; }
    public int TargetMinHsnDigits { get; private set; }
    public string TargetFingerprint { get; private set; } = string.Empty;
    public Guid RequestedByUserId { get; private set; }
    public Guid? GoodsCursorId { get; private set; }
    public Guid? ServicesCursorId { get; private set; }
    public bool GoodsEnumerationComplete { get; private set; }
    public bool ServicesEnumerationComplete { get; private set; }
    public int TotalCount { get; private set; }
    public int ScannedCount { get; private set; }
    public int ReadyCount { get; private set; }
    public int NeedsReviewCount { get; private set; }
    public int AppliedCount { get; private set; }
    public int FailedCount { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTimeOffset? LeaseExpiresAt { get; private set; }
    public string? LastErrorCode { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public uint Version { get; private set; }

    private GstCatalogueScan() { }

    public static GstCatalogueScan Create(
        Guid shopId,
        Guid requestedByUserId,
        (GstCatalogueScanTargetMode TargetMode, int? TargetTaxProfileRevision, TaxRegime TargetTaxRegime) target,
        (string? TargetGstin, string TargetStateCode) registration,
        (DateOnly TargetEffectiveDate, int TargetMinHsnDigits) requirements,
        string targetFingerprint)
    {
        var (targetMode, targetTaxProfileRevision, targetTaxRegime) = target;
        var (targetGstin, targetStateCode) = registration;
        var (targetEffectiveDate, targetMinHsnDigits) = requirements;
        return new GstCatalogueScan
        {
            ShopId = shopId,
            RequestedByUserId = requestedByUserId,
            Status = GstCatalogueScanStatus.Queued,
            TargetMode = targetMode,
            TargetTaxProfileRevision = targetTaxProfileRevision,
            TargetTaxRegime = targetTaxRegime,
            TargetGstin = targetGstin,
            TargetStateCode = targetStateCode,
            TargetEffectiveDate = targetEffectiveDate,
            TargetMinHsnDigits = targetMinHsnDigits,
            TargetFingerprint = targetFingerprint,
        };
    }

    public void Claim(DateTimeOffset leaseExpiresAt)
    {
        Status = GstCatalogueScanStatus.Running;
        AttemptCount++;
        LeaseExpiresAt = leaseExpiresAt;
        LastErrorCode = null;
    }

    public void UpdateProgress(
        (Guid? GoodsCursorId, bool GoodsComplete) goods,
        (Guid? ServicesCursorId, bool ServicesComplete) services,
        (int TotalCount, int ScannedCount) progress,
        (int ReadyCount, int NeedsReviewCount) review,
        int appliedCount,
        int failedCount)
    {
        var (goodsCursorId, goodsComplete) = goods;
        var (servicesCursorId, servicesComplete) = services;
        var (totalCount, scannedCount) = progress;
        var (readyCount, needsReviewCount) = review;
        GoodsCursorId = goodsCursorId;
        GoodsEnumerationComplete = goodsComplete;
        ServicesCursorId = servicesCursorId;
        ServicesEnumerationComplete = servicesComplete;
        TotalCount = totalCount;
        ScannedCount = scannedCount;
        ReadyCount = readyCount;
        NeedsReviewCount = needsReviewCount;
        AppliedCount = appliedCount;
        FailedCount = failedCount;
    }

    public void RefreshCounts(
        int totalCount,
        int scannedCount,
        int readyCount,
        int needsReviewCount,
        int appliedCount,
        int failedCount)
    {
        TotalCount = totalCount;
        ScannedCount = scannedCount;
        ReadyCount = readyCount;
        NeedsReviewCount = needsReviewCount;
        AppliedCount = appliedCount;
        FailedCount = failedCount;
    }

    public void Complete(DateTimeOffset completedAt)
    {
        Status = GstCatalogueScanStatus.Completed;
        LeaseExpiresAt = null;
        LastErrorCode = null;
        CompletedAt = completedAt;
    }

    public void RequeueForRetry()
    {
        Status = GstCatalogueScanStatus.Queued;
        LeaseExpiresAt = null;
        LastErrorCode = null;
        CompletedAt = null;
    }

    public void ReturnToQueueOnShutdown()
    {
        Status = GstCatalogueScanStatus.Queued;
        LeaseExpiresAt = null;
        if (AttemptCount > 0)
        {
            AttemptCount--;
        }
    }

    public void Fail(string errorCode)
    {
        Status = GstCatalogueScanStatus.Failed;
        LeaseExpiresAt = null;
        LastErrorCode = errorCode;
    }

    public void RenewLease(DateTimeOffset leaseExpiresAt)
    {
        LeaseExpiresAt = leaseExpiresAt;
        UpdatedAt = DateTime.UtcNow;
    }
}
