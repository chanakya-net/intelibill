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

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public static GstCatalogueScan Create(
        Guid shopId,
        Guid requestedByUserId,
        GstCatalogueScanTargetMode targetMode,
        int? targetTaxProfileRevision,
        TaxRegime targetTaxRegime,
        string? targetGstin,
        string targetStateCode,
        DateOnly targetEffectiveDate,
        int targetMinHsnDigits,
        string targetFingerprint)
#pragma warning restore IB1004
    {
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

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public void UpdateProgress(
        Guid? goodsCursorId,
        bool goodsComplete,
        Guid? servicesCursorId,
        bool servicesComplete,
        int totalCount,
        int scannedCount,
        int readyCount,
        int needsReviewCount,
        int appliedCount,
        int failedCount)
#pragma warning restore IB1004
    {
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
