using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

public sealed record ReviewReopeningCommand(string? Reason, bool OwnerConsentConfirmed, string? OwnerConsentReference,
    Guid OwnerConsentUserId, DateTimeOffset OwnerConsentAt, string? OwnerConsentEvidence,
    long ExpectedVersion, string? ImpactDigest, Guid OperationKey)
{
    public override string ToString() => nameof(ReviewReopeningCommand);

    internal bool IsValid() => ExpectedVersion > 0 && OperationKey != Guid.Empty &&
        EntitlementSnapshotsV1.IsDigest(ImpactDigest) && Text(Reason, 1000) && OwnerConsentConfirmed &&
        Text(OwnerConsentReference, 120) && Text(OwnerConsentEvidence, 2000);

    private static bool Text(string? value, int max) => value is { Length: > 0 } && value.Length <= max
        && !string.IsNullOrWhiteSpace(value) && !value.Any(character => char.IsControl(character) && character != '\n');
}

public sealed record ReopeningImpact(Guid ClosureId, string ClosureScope, DateTimeOffset ClosedAt, Guid ShopId,
    string ShopName, Guid AffiliationRequestId, long Version, DateTimeOffset EvaluatedAt, SubscriptionTermStatusV1? Coverage,
    bool CoverageAdequate, long OtherActiveClosures, ReleaseRestrictionImpact? SurvivingSuspension, string ImpactDigest)
{
    public ReopeningConsentV1[] OwnerConsents { get; init; } = [];
}

public sealed record ReopeningTarget(Guid ClosureId, Guid ShopId, Guid AffiliationRequestId, string ShopName,
    string ClosureScope, DateTimeOffset ClosedAt, long Version, bool Reopened, long OtherActiveClosures);

public sealed record ShopClosureStatus(DateTimeOffset? ClosedAt, DateTimeOffset? ReopenedAt, long? ReopeningRevision);

public sealed record CheckoutClosureStatus(Guid ShopId, bool Closed, long? ReopeningRevision, bool ReopeningAcknowledged);

public sealed record ReopeningDecision(Guid Id, Guid ClosureId, Guid ShopId, long Version, DateTimeOffset ReopenedAt);

public sealed record ReopeningOutcome(ReopeningDecision Decision, bool Created);

public sealed record ReopeningOperation(Guid Id, Guid ClosureId, Guid ShopId, long Version,
    DateTimeOffset ReopenedAt, Guid ReopenedBy, string PayloadDigest)
{
    internal ReopeningDecision Decision => new(Id, ClosureId, ShopId, Version, ReopenedAt);
}

public sealed record NewReopening(ReopeningDecision Decision, Guid AccountId, Guid AffiliationRequestId,
    Guid AdminId, Guid SessionId, DateTimeOffset MfaAt, DateTimeOffset EvaluatedAt, string PayloadDigest, ReviewReopeningCommand Command,
    SubscriptionTermStatusV1 Coverage);
