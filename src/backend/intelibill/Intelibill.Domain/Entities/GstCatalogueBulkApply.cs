using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Entities;

public sealed class GstCatalogueBulkApply : BaseEntity
{
    public Guid ShopId { get; private set; }
    public Guid ScanId { get; private set; }
    public string OperationKey { get; private set; } = string.Empty;
    public string RequestHash { get; private set; } = string.Empty;
    public int ActivationRevision { get; private set; }
    public GstCataloguePricePolicy PricePolicy { get; private set; }
    public GstCatalogueBulkApplyStatus Status { get; private set; } = GstCatalogueBulkApplyStatus.Running;
    public Guid RequestedByUserId { get; private set; }
    public int TotalCount { get; private set; }
    public int AppliedCount { get; private set; }
    public int StaleCount { get; private set; }
    public int FailedCount { get; private set; }
    public string ResultsJson { get; private set; } = "[]";
    public DateTimeOffset? CompletedAt { get; private set; }

    private GstCatalogueBulkApply() { }

#pragma warning disable CA1062 // An explicit null guard on operationKey would change exception behavior.
    public static GstCatalogueBulkApply Create(
        (Guid ShopId, Guid ScanId) scope,
        (string OperationKey, string RequestHash) operation,
        int activationRevision,
        GstCataloguePricePolicy pricePolicy,
        Guid requestedByUserId,
        int totalCount)
    {
        var (shopId, scanId) = scope;
        var (operationKey, requestHash) = operation;
        return new GstCatalogueBulkApply
        {
            ShopId = shopId,
            ScanId = scanId,
            OperationKey = operationKey.Trim(),
            RequestHash = requestHash,
            ActivationRevision = activationRevision,
            PricePolicy = pricePolicy,
            Status = GstCatalogueBulkApplyStatus.Running,
            RequestedByUserId = requestedByUserId,
            TotalCount = totalCount,
            ResultsJson = "[]",
        };
    }
#pragma warning restore CA1062

    public void UpdateProgress(int appliedCount, int staleCount, int failedCount, string resultsJson)
    {
        AppliedCount = appliedCount;
        StaleCount = staleCount;
        FailedCount = failedCount;
        ResultsJson = resultsJson;
    }

    public void Complete(int appliedCount, int staleCount, int failedCount, string resultsJson, DateTimeOffset completedAt)
    {
        AppliedCount = appliedCount;
        StaleCount = staleCount;
        FailedCount = failedCount;
        ResultsJson = resultsJson;
        Status = staleCount > 0 || failedCount > 0
            ? GstCatalogueBulkApplyStatus.PartialFailure
            : GstCatalogueBulkApplyStatus.Completed;
        CompletedAt = completedAt;
    }
}
