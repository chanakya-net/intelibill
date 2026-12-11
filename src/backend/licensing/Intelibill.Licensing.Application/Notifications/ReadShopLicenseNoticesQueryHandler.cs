using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// A merchant shop's current licence notices under a verified delegation: only the current applicable status of the
/// shop's live coverage, read from persisted notice rows. Strictly read-only.
/// </summary>
public sealed class ReadShopLicenseNoticesQueryHandler(
    IBillingDelegationAccess access,
    ISubscriptionStatusStore statusStore,
    ISubscriptionAccessFactsReader factsReader,
    ISuspensionStore suspensions,
    IClosureStore closures,
    ILicenseNoticeReader reader,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<ShopLicenseNoticesV1>> Handle(ReadShopLicenseNoticesQuery query, CancellationToken ct)
    {
        var (delegation, shopId, after) = query;
        if (delegation.AccountId is not null
            || delegation.Action != LicenseNoticesV1.ShopRead
            || shopId == Guid.Empty
            || after == Guid.Empty)
        {
            return Task.FromResult<ErrorOr<ShopLicenseNoticesV1>>(Errors.Billing.DelegationInvalid);
        }

        return access.ExecuteAsync<ShopLicenseNoticesV1>(
            delegation,
            (scope, token) => ReadCurrentShopNoticesAsync(scope, shopId, after, token),
            ct);
    }

    private async Task<ErrorOr<ShopLicenseNoticesV1>> ReadCurrentShopNoticesAsync(
        IBillingDelegationScope scope,
        Guid shopId,
        Guid? after,
        CancellationToken ct)
    {
        var now = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
        await statusStore.UseShopAsync(shopId, ct);
        var coverage = await factsReader.ReadShopAsync(shopId, ct, now);
        if (coverage is null)
        {
            return LicenseNoticeProjections.EmptyShopNotices(shopId, now);
        }

        await scope.UseAccountAsync(coverage.AccountId, ct);
        var closure = await closures.ReadShopClosureStatusAsync(coverage.AccountId, shopId, ct);
        if (closure.ClosedAt is not null && closure.ReopenedAt is null)
        {
            return LicenseNoticeProjections.EmptyShopNotices(shopId, now);
        }

        var baseline = coverage.Term is { } baselineTerm ? SubscriptionStatusProjection.ToFacts(baselineTerm) : null;
        var grants = (coverage.Grants ?? []).Select(SubscriptionStatusProjection.ToFacts).ToArray();
        var chosen = ComplimentaryAccessPolicy.Select(baseline, grants, now);
        if (chosen is not -1 || coverage.Term is not { } currentTerm || baseline is null
            || baseline.Evidence != TermEvidenceState.Complete
            || baseline.Basis is null
            || baseline.RenewedAtEnd)
        {
            // Active complimentary grant, missing/incomplete term, or already-renewed predecessor has no due warning.
            return LicenseNoticeProjections.EmptyShopNotices(shopId, now);
        }

        if (after is not null)
        {
            return LicenseNoticeProjections.EmptyShopNotices(shopId, now);
        }

        var suspension = await suspensions.ReadCustomerAsync(coverage.AccountId, shopId, now, ct);
        var restriction = suspension is not null && suspension.EffectiveAt <= now
            ? NoticeRestrictionScope.Full
            : NoticeRestrictionScope.None;
        var sourceRevision = await BuildCurrentShopSourceRevisionAsync(coverage.AccountId, currentTerm, baseline, ct);
        var page = await reader.ReadCurrentDueShopNoticeAsync(
            coverage.AccountId,
            shopId,
            scope.ActorId,
            currentTerm.TermId,
            sourceRevision,
            now,
            ct);
        var items = page.Rows.Select(row => LicenseNoticeProjections.ProjectShopNotice(row, restriction)).ToArray();
        return new ShopLicenseNoticesV1(
            LicenseNoticesV1.SchemaVersion,
            shopId,
            now,
            items,
            page.NextDueAt,
            NextCursor: null);
    }

    private async Task<string> BuildCurrentShopSourceRevisionAsync(
        Guid accountId,
        TermFactsRow currentTerm,
        SubscriptionAccessFacts baseline,
        CancellationToken ct)
    {
        var trialExtRev = currentTerm.Trial is not null
            ? await reader.ReadTrialExtensionRevisionAsync(accountId, currentTerm.TermId, ct)
            : 0;
        var cancelVersion = SubscriptionStatusProjection.ActiveCancellation(currentTerm)?.Version ?? 0L;
        return NotificationSchedulePolicy.BuildOperationalSourceRevision(
            baseline.Basis!.Value.ToString(),
            currentTerm.TermId,
            NotificationSchedulePolicy.OperationalFacts(baseline, currentTerm.StartsAt, currentTerm.PaidFrom, currentTerm.HandoffEndsAt),
            trialExtRev,
            cancelVersion);
    }
}
