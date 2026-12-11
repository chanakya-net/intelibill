using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Licensing.Offline;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

public enum OfflineLicenceHistoryDecision
{
    ObserveOnlyAllow = 1,
    Supported = 2,
    Hold = 3,
    Denied = 4,
}

/// <summary>Safe, bounded observation facts for persistence and case detail display (never raw tokens).</summary>
public sealed record OfflineLicenceObservationFact(
    string ReasonCode,
    string Subreason,
    string? ComparedField = null,
    DateTimeOffset? WindowStart = null,
    DateTimeOffset? WindowEnd = null,
    long? ObservedAccountRevision = null,
    long? ObservedShopRevision = null,
    DateTimeOffset? SourceCompletionCutoff = null,
    Guid? CompetingSubmissionId = null);

public sealed record OfflineLicenceHistoryResult(
    OfflineLicenceHistoryDecision Decision,
    Error? Error = null,
    OfflineLicenceObservationFact? Observation = null,
    OfflineLicensePermit? MatchedPermit = null,
    OfflineLicenseGrant? MatchedGrant = null,
    DateTimeOffset? SourceCompletionCutoff = null)
{
    public OfflineSalePostingOutcome? ToPostingOutcome() => Decision switch
    {
        OfflineLicenceHistoryDecision.ObserveOnlyAllow or OfflineLicenceHistoryDecision.Supported => null,
        OfflineLicenceHistoryDecision.Denied => new OfflineSalePostingOutcome.Rejected(Error!.Value),
        _ => new OfflineSalePostingOutcome.Held(
            ReconciliationIssueType.LicenseHistoryReview,
            Error!.Value,
            Error.Value.Description,
            [],
            Observation),
    };
}

public interface IOfflineLicenceHistoryAuthority
{
    Task<OfflineSalePostingOutcome?> EvaluateAsync(ShopLicenceLease licence, OfflineSalePostingRequest request, CancellationToken ct);

    Task<OfflineLicenceHistoryResult> AssessAsync(
        ShopLicenceLease licence,
        OfflineSalePostingRequest request,
        bool existingHistoryHold,
        CancellationToken ct);
}

internal sealed partial class OfflineLicenceHistoryAuthority(IOfflineLicenceEvidenceStore store, IOfflineLicencePermitIssuer issuer)
    : IOfflineLicenceHistoryAuthority
{
    public async Task<OfflineSalePostingOutcome?> EvaluateAsync(
        ShopLicenceLease licence,
        OfflineSalePostingRequest request,
        CancellationToken ct) =>
        (await AssessAsync(licence, request, request.IsExistingHistoryReview, ct)).ToPostingOutcome();

    public async Task<OfflineLicenceHistoryResult> AssessAsync(
        ShopLicenceLease licence,
        OfflineSalePostingRequest request,
        bool existingHistoryHold,
        CancellationToken ct)
    {
        var decision = licence.CurrentDecision();
        var review = new LicenceReview(licence, decision);
        if (!decision.Enforced && !existingHistoryHold)
        {
            return new(OfflineLicenceHistoryDecision.ObserveOnlyAllow, SourceCompletionCutoff: decision.SourceCompletionCutoff);
        }

        if (decision.Denial is { } denial && (decision.Enforced || existingHistoryHold))
        {
            var subreason = string.Equals(denial.Code, Errors.Licence.SecuritySuspended.Code, StringComparison.Ordinal)
                ? "SecuritySuspended"
                : "LicenceDenied";
            var obs = new OfflineLicenceObservationFact(
                denial.Code, subreason, "restriction",
                ObservedAccountRevision: licence.AccountRevision,
                ObservedShopRevision: licence.ShopRevision,
                SourceCompletionCutoff: decision.SourceCompletionCutoff);
            return decision.Enforced
                ? new(OfflineLicenceHistoryDecision.Denied, denial, obs, SourceCompletionCutoff: decision.SourceCompletionCutoff)
                : new(
                    OfflineLicenceHistoryDecision.Hold,
                    Errors.OfflineLicenceHistory.RestrictionConflict,
                    obs,
                    SourceCompletionCutoff: decision.SourceCompletionCutoff);
        }

        if (request.Lease is not { } lease)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceMissing, "LeaseMissing", "leaseId");
        }

        if (licence.UndatedTradingRestriction)
        {
            return review.Hold(Errors.OfflineLicenceHistory.RestrictionConflict, "UndatedTradingRestriction", "restriction");
        }

        var competingId = await store.FindConflictingReceiptIdAsync(
            request.ShopId, request.DeviceId, request.ClientSaleId,
            request.Sale.InvoiceNumber.Trim(), request.PayloadHash, ct);
        if (competingId is { } competing)
        {
            return review.Hold(
                Errors.OfflineLicenceHistory.ConflictingReceipt, "CompetingReceipt", "payloadHash",
                details: new ObservationDetails(CompetingSubmissionId: competing));
        }

        var evidence = request.Sale.LicenceEvidence;
        if (evidence is { IsObject: false })
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceUnsupported, "EvidenceMalformed", "licenceEvidence");
        }

        if (evidence is { Version: not 1 })
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceUnsupported, "EvidenceVersionUnsupported", "version");
        }

        if (request.AttributedUserId == Guid.Empty)
        {
            var subreason = request.Sale.IssuedByUserId.HasValue ? "IssuerUnverified" : "IssuerMissing";
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceMissing, subreason, "issuedByUserId");
        }

        if (evidence is null)
        {
            return await CheckUnanchoredLeaseAsync(licence, decision, request, lease, existingHistoryHold, ct);
        }

        return await CheckPermitAsync(licence, decision, request, evidence, lease, ct);
    }

    private async Task<OfflineLicenceHistoryResult> CheckUnanchoredLeaseAsync(
        ShopLicenceLease licence,
        LicenceDecision decision,
        OfflineSalePostingRequest request,
        InvoiceLease lease,
        bool existingHistoryHold,
        CancellationToken ct)
    {
        var review = new LicenceReview(licence, decision);
        if (await store.HasGrantForLeaseAsync(request.ShopId, lease.Id, ct))
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceMissing, "EvidenceMissingOnAnchoredLease", "licenceEvidence");
        }

        if (existingHistoryHold && !decision.Enforced)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceMissing, "ObserveOnlyUnproven", "licenceEvidence");
        }

        var soldAt = request.Sale.SoldAt;
        if (lease.ReservedByUserId != request.AttributedUserId)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceMissing, "LeaseReserverUnproven", "leaseId");
        }

        if (request.FirstReceivedAt is not { } receipt
            || soldAt < lease.ReservedAt - OfflineIssueTimingPolicy.ClockSkewAllowance
            || soldAt >= lease.ExpiresAt
            || soldAt > receipt + OfflineIssueTimingPolicy.ClockSkewAllowance
            || FiscalYear.ForDate(soldAt).StartYear != lease.FiscalYearStart)
        {
            return review.Hold(
                Errors.OfflineLicenceHistory.OutsidePermitWindow, "OutsideLeaseWindow", "soldAt",
                details: new ObservationDetails(lease.ReservedAt, lease.ExpiresAt));
        }

        if (licence.ReleasedAccountRestriction > 0 || licence.ReleasedShopRestriction > 0)
        {
            return review.Hold(Errors.OfflineLicenceHistory.RestrictionConflict, "RestrictionReleasedAfterIssue", "restriction");
        }

        if (decision.SourceCompletionCutoff <= soldAt
            || (decision.Status == "TradingRestricted" && decision.SourceCompletionCutoff is null))
        {
            return review.Hold(Errors.OfflineLicenceHistory.RestrictionConflict, "SoldAtAtOrAfterCutoff", "soldAt");
        }

        if (decision.Outcome == LicenceOutcome.RequiresProvenSource && decision.SourceCompletionCutoff is null)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceMissing, "CutoffUnknown", "sourceCompletionCutoff");
        }

        return await CheckRetainedCommercialCoverageAsync(licence, decision, request.ShopId, soldAt, ct);
    }

    private async Task<OfflineLicenceHistoryResult> CheckRetainedCommercialCoverageAsync(
        ShopLicenceLease licence,
        LicenceDecision decision,
        Guid shopId,
        DateTimeOffset soldAt,
        CancellationToken ct)
    {
        var review = new LicenceReview(licence, decision);
        if (licence.AccountId is not { } accountId || licence.AffiliationRequestId is not { } affiliationId)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceMissing, "HistoricalCoverageUnproven", "licenceEvidence");
        }

        var rows = await store.ReadGrantEvidenceAsync(shopId, accountId, affiliationId, ct);
        var covered = false;
        foreach (var row in rows)
        {
            if (licence.ShopRevision is { } maxShop && row.ShopRevision > maxShop)
            {
                continue;
            }

            if (licence.AccountRevision is { } maxAccount && row.AccountRevision > maxAccount)
            {
                continue;
            }

            if (!TryDecodeSnapshot(row.Payload, out var snapshot))
            {
                continue;
            }

            if (HasRestrictionCovering(snapshot, soldAt))
            {
                return review.Hold(Errors.OfflineLicenceHistory.RestrictionConflict, "HistoricalRestrictionConflict", "restriction");
            }

            if (CoversSaleInstant(snapshot, row.IssuedAt, soldAt))
            {
                covered = true;
            }
        }

        return covered
            ? new(OfflineLicenceHistoryDecision.Supported, SourceCompletionCutoff: decision.SourceCompletionCutoff)
            : review.Hold(Errors.OfflineLicenceHistory.EvidenceMissing, "HistoricalCoverageUnproven", "licenceEvidence");
    }

    private static bool IsTemporaryVerificationFailure(Error error) =>
        string.Equals(error.Code, Errors.OfflinePermit.UnknownKey.Code, StringComparison.Ordinal)
        || string.Equals(error.Code, Errors.OfflinePermit.AuthorityUnavailable.Code, StringComparison.Ordinal)
        || string.Equals(error.Code, Errors.Licence.VerificationUnavailable.Code, StringComparison.Ordinal);

    private static bool TryDecodeSnapshot(byte[] payload, out EntitlementSnapshotV1 snapshot)
    {
        try
        {
            var decoded = JsonSerializer.Deserialize<EntitlementSnapshotV1>(payload, EntitlementSnapshotsV1.Json);
            if (decoded is not null && decoded.HasValidIdentity())
            {
                snapshot = decoded;
                return true;
            }
        }
        catch (JsonException)
        {
        }

        snapshot = null!;
        return false;
    }

    private static bool HasRestrictionCovering(EntitlementSnapshotV1 snapshot, DateTimeOffset soldAt)
    {
        if (snapshot.Shop is { } shop)
        {
            if (shop.State == ShopClosuresV1.Closed || shop.ClosureRevision > 0 || shop.ReopenedRevision > 0 || shop.ReleasedRevision > 0)
            {
                return true;
            }

            if (shop.State == "Suspended" && (shop.Suspension is null || shop.Suspension.EffectiveAt <= soldAt))
            {
                return true;
            }
        }

        if (snapshot.Account is { } account)
        {
            if (account.ReleasedRevision > 0 || account.PreviousReleaseRevision > 0)
            {
                return true;
            }

            if (account.Restriction is "Trading" or "Security" && (account.Suspension is null || account.Suspension.EffectiveAt <= soldAt))
            {
                return true;
            }
        }

        return false;
    }

    private static bool CoversSaleInstant(EntitlementSnapshotV1 snapshot, DateTimeOffset issuedAt, DateTimeOffset soldAt) =>
        snapshot.Shop is { State: "Active" or "Grace", StartsAt: { } startsAt, AccessEndsAt: { } endsAt } shop
        && snapshot.Account is { Restriction: "Unrestricted" } account
        && shop.IsValid() && EntitlementSnapshotsV1.ReadRestrictionError(account) is null
        && shop.UpstreamVerifiedAt <= issuedAt
        && account.UpstreamVerifiedAt <= issuedAt
        && shop.UpstreamVerifiedAt <= soldAt
        && account.UpstreamVerifiedAt <= soldAt
        && startsAt <= soldAt
        && soldAt < endsAt;

    private readonly record struct LicenceReview(ShopLicenceLease Licence, LicenceDecision Decision)
    {
        public OfflineLicenceHistoryResult Hold(
            Error error,
            string subreason,
            string? comparedField,
            OfflineLicensePermit? permit = null,
            OfflineLicenseGrant? grant = null,
            ObservationDetails details = default)
        {
            var observation = new OfflineLicenceObservationFact(
                error.Code,
                subreason,
                comparedField,
                details.WindowStart ?? permit?.NotBefore,
                details.WindowEnd ?? permit?.ValidUntil,
                Licence.AccountRevision,
                Licence.ShopRevision,
                Decision.SourceCompletionCutoff,
                details.CompetingSubmissionId);
            return new(OfflineLicenceHistoryDecision.Hold, error, observation, permit, grant, Decision.SourceCompletionCutoff);
        }
    }

    private readonly record struct ObservationDetails(
        DateTimeOffset? WindowStart = null,
        DateTimeOffset? WindowEnd = null,
        Guid? CompetingSubmissionId = null);
}
