namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// A trial the accepted order named, with the shop's recorded trial and its latest extension (if any), read in
/// the fulfilment transaction. <c>TrialStartsAt</c> is null when the account holds no trial for the shop.
/// </summary>
public sealed record TrialConversionFacts(Guid ShopId, int SourceRevision, DateTimeOffset SourceEndsAt,
    DateTimeOffset? TrialStartsAt, DateTimeOffset? TrialEndsAt, int? ExtensionRevision, DateTimeOffset? ExtensionEndsAt,
    bool AlreadyLinked);

public static class PaymentTrialConversionPolicy
{
#pragma warning disable CA1062 // An explicit null guard on trial would change exception behavior.
    /// <summary>
    /// Each converted trial must still be exactly the trial the order accepted (same revision and end, counting its
    /// latest extension), must have started by the paid start, and its shop must not be linked to the order yet.
    /// </summary>
    public static bool Converts(TrialConversionFacts trial, DateTimeOffset paidStartsAt) =>
        trial.TrialStartsAt is { } startsAt && paidStartsAt >= startsAt && !trial.AlreadyLinked &&
        trial.SourceRevision == (trial.ExtensionRevision ?? 0) && trial.SourceEndsAt == (trial.ExtensionEndsAt ?? trial.TrialEndsAt);
#pragma warning restore CA1062
}
