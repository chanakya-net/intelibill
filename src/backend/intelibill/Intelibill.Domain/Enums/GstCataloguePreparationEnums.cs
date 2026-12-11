namespace Intelibill.Domain.Enums;

public enum GstCatalogueScanStatus
{
    Queued = 1,
    Running = 2,
    Completed = 3,
    Failed = 4,
    Superseded = 5,
}

public enum GstCatalogueScanTargetMode
{
    Draft = 1,
    Committed = 2,
}

public enum GstCatalogueSellableKind
{
    Item = 1,
    Service = 2,
}

public enum GstCatalogueScanRowStatus
{
    Pending = 1,
    ReadyToApply = 2,
    NeedsReview = 3,
    Applied = 4,
    FailedLookup = 5,
}

public enum GstCataloguePricePolicy
{
    KeepSellingPrice = 1,
    AddGstToSellingPrice = 2,
}

public enum GstCatalogueBulkApplyStatus
{
    Running = 1,
    Completed = 2,
    PartialFailure = 3,
}
