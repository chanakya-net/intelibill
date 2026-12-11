using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Licensing.Offline;
using Intelibill.Domain.Entities;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

internal sealed partial class OfflineLicenceHistoryAuthority
{
    private async Task<OfflineLicenceHistoryResult> CheckPermitAsync(
        ShopLicenceLease licence,
        LicenceDecision decision,
        OfflineSalePostingRequest request,
        FrozenLicenceEvidence evidence,
        InvoiceLease lease,
        CancellationToken ct)
    {
        var review = new LicenceReview(licence, decision);
        if (evidence.Id("snapshotId") is not { } snapshot)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "SnapshotIdInvalid", "snapshotId");
        }

        if (evidence.Id("leaseId") != lease.Id)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "LeaseMismatch", "leaseId");
        }

        if (request.Sale.IssuedByUserId != request.AttributedUserId)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "IssuerMismatch", "issuedByUserId");
        }

        var permit = await store.FindPermitAsync(request.ShopId, snapshot, ct);
        if (CheckMatchedPermit(permit, request, evidence, lease.Id, licence, decision) is { } permitFailure)
        {
            return permitFailure;
        }

        var grant = await store.FindGrantAsync(request.ShopId, permit!.GrantId, ct);
        if (CheckMatchedGrant(grant, permit, request, evidence, lease, (licence, decision)) is { } grantFailure)
        {
            return grantFailure;
        }

        if (licence.ReleasedAccountRestriction > permit.CurrentAccountRevision
            || licence.ReleasedShopRestriction > permit.CurrentShopRevision)
        {
            return review.Hold(
                Errors.OfflineLicenceHistory.RestrictionConflict, "RestrictionReleasedAfterPermit", "restriction",
                permit, grant);
        }

        var soldAt = request.Sale.SoldAt;
        if (CheckPermitWindow(permit, grant!, soldAt, request.FirstReceivedAt, licence, decision) is { } windowFailure)
        {
            return windowFailure;
        }

        var scope = new OfflinePermitScope(request.ShopId, request.AttributedUserId, grant!.SessionId, request.DeviceId, lease.Id);
        var proof = await issuer.VerifyAsync(permit.SignedPermit, scope, soldAt, ct);
        if (proof.IsError)
        {
            var subreason = IsTemporaryVerificationFailure(proof.FirstError) ? "VerificationKeyUnavailable" : "SignatureInvalid";
            var field = subreason == "VerificationKeyUnavailable" ? "keyId" : "signedPermit";
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, subreason, field, permit, grant);
        }

        if (proof.Value.PermitId != permit.Id || proof.Value.GrantId != grant.Id
            || proof.Value.GrantSha256 != evidence.Text("grantSha256")
            || proof.Value.SnapshotId != snapshot
            || proof.Value.AccountId != grant.AccountId
            || proof.Value.TillSessionId != request.Sale.Till?.SessionId)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "ClaimMismatch", "signedPermit", permit, grant);
        }

        if (decision.SourceCompletionCutoff <= soldAt
            || (decision.Status == "TradingRestricted" && decision.SourceCompletionCutoff is null))
        {
            return review.Hold(Errors.OfflineLicenceHistory.RestrictionConflict, "SoldAtAtOrAfterCutoff", "soldAt", permit, grant);
        }

        return new(OfflineLicenceHistoryDecision.Supported, MatchedPermit: permit, MatchedGrant: grant,
            SourceCompletionCutoff: decision.SourceCompletionCutoff);
    }

    private static OfflineLicenceHistoryResult? CheckMatchedPermit(
        OfflineLicensePermit? permit,
        OfflineSalePostingRequest request,
        FrozenLicenceEvidence evidence,
        Guid leaseId,
        ShopLicenceLease licence,
        LicenceDecision decision)
    {
        var review = new LicenceReview(licence, decision);
        if (permit is null
            || request.ReceivedPermitId != permit.Id || evidence.Id("permitId") != permit.Id || evidence.Id("grantId") != permit.GrantId)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "PermitNotMatched", "permitId", permit);
        }

        if (evidence.Text("keyId") != permit.KeyId)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "KeyMismatch", "keyId", permit);
        }

        if (evidence.Text("signedPermit") != permit.SignedPermit)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "SignatureMismatch", "signedPermit", permit);
        }

        if (permit.TillSessionId != request.Sale.Till?.SessionId)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "TillSessionMismatch", "tillSessionId", permit);
        }

        if (permit.LeaseId != leaseId || permit.UserId != request.AttributedUserId
            || !string.Equals(permit.DeviceId, request.DeviceId, StringComparison.Ordinal))
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "ActorScopeMismatch", "scope", permit);
        }

        return null;
    }

    private static OfflineLicenceHistoryResult? CheckMatchedGrant(
        OfflineLicenseGrant? grant,
        OfflineLicensePermit permit,
        OfflineSalePostingRequest request,
        FrozenLicenceEvidence evidence,
        InvoiceLease lease,
        (ShopLicenceLease Licence, LicenceDecision Decision) authority)
    {
        var (licence, decision) = authority;
        var review = new LicenceReview(licence, decision);

        if (grant is null || (request.ReceivedGrantId is { } capturedGrant && capturedGrant != grant.Id) || grant.LeaseId != lease.Id)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "GrantNotMatched", "grantId", permit);
        }

        if (grant.AccountId != licence.AccountId || grant.AffiliationRequestId != licence.AffiliationRequestId)
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "AffiliationMismatch", "grantId", permit, grant);
        }

        if (grant.UserId != request.AttributedUserId
            || !string.Equals(grant.DeviceId, request.DeviceId, StringComparison.Ordinal)
            || permit.SessionId != grant.SessionId
            || (lease.ReservedByUserId is { } reserver && reserver != grant.UserId)
            || (lease.ReservedBySessionId is { } reservedSession && reservedSession != grant.SessionId))
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "ActorScopeMismatch", "scope", permit, grant);
        }

        if (evidence.Text("grantSha256") != OfflinePermitContractV1.Digest(grant.SignedGrant))
        {
            return review.Hold(Errors.OfflineLicenceHistory.EvidenceInvalid, "GrantDigestMismatch", "grantSha256", permit, grant);
        }

        return null;
    }

    private static OfflineLicenceHistoryResult? CheckPermitWindow(
        OfflineLicensePermit permit,
        OfflineLicenseGrant grant,
        DateTimeOffset soldAt,
        DateTimeOffset? firstReceivedAt,
        ShopLicenceLease licence,
        LicenceDecision decision)
    {
        var review = new LicenceReview(licence, decision);
        if (soldAt < permit.NotBefore)
        {
            return review.Hold(Errors.OfflineLicenceHistory.OutsidePermitWindow, "SoldAtBeforePermit", "soldAt", permit, grant);
        }

        if (soldAt >= permit.ValidUntil)
        {
            return review.Hold(
                Errors.OfflineLicenceHistory.OutsidePermitWindow, "SoldAtAtOrAfterPermitEnd", "soldAt",
                permit, grant);
        }

        if (firstReceivedAt is not { } receipt || receipt < permit.NotBefore)
        {
            return review.Hold(
                Errors.OfflineLicenceHistory.OutsidePermitWindow, "FirstReceiptBeforePermit", "firstReceivedAt",
                permit, grant);
        }

        if (soldAt > receipt + OfflineIssueTimingPolicy.ClockSkewAllowance)
        {
            return review.Hold(
                Errors.OfflineLicenceHistory.OutsidePermitWindow, "SoldAtAfterFirstReceiptSkew", "soldAt",
                permit, grant);
        }

        return null;
    }
}
