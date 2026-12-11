using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// A merchant billing account's current licence notices under a verified delegation: only the current applicable
/// status per live commercial source, read from persisted notice rows. Strictly read-only.
/// </summary>
public sealed class ReadAccountLicenseNoticesQueryHandler(
    IBillingDelegationAccess access,
    IClosureStore closures,
    ILicenseNoticeReader reader,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<AccountLicenseNoticesV1>> Handle(ReadAccountLicenseNoticesQuery query, CancellationToken ct)
    {
        var (delegation, accountId, after) = query;
        if (delegation.AccountId != accountId
            || delegation.Action != LicenseNoticesV1.AccountRead
            || accountId == Guid.Empty
            || after == Guid.Empty)
        {
            return Task.FromResult<ErrorOr<AccountLicenseNoticesV1>>(Errors.Billing.DelegationInvalid);
        }

        // Delegation transaction already locks active Owner/Manager membership FOR SHARE.
        return access.ExecuteAsync<AccountLicenseNoticesV1>(
            delegation,
            (scope, token) => ReadCurrentAccountNoticesAsync(accountId, scope.ActorId, after, token),
            ct);
    }

    private async Task<ErrorOr<AccountLicenseNoticesV1>> ReadCurrentAccountNoticesAsync(
        Guid accountId,
        Guid actorId,
        Guid? after,
        CancellationToken ct)
    {
        var now = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
        if (await closures.AccountClosedAsync(accountId, ct))
        {
            return new AccountLicenseNoticesV1(LicenseNoticesV1.SchemaVersion, accountId, now, [], null, null);
        }

        var activeSources = await reader.ReadCurrentAccountSourcesAsync(accountId, actorId, now, ct);
        if (activeSources.Count == 0)
        {
            return new AccountLicenseNoticesV1(LicenseNoticesV1.SchemaVersion, accountId, now, [], null, null);
        }

        var bySource = activeSources.ToDictionary(source => source.SourceId);
        var page = await reader.ReadCurrentDueAccountNoticesAsync(
            accountId,
            actorId,
            activeSources,
            now,
            after,
            LicenseNoticesV1.PageSize,
            ct);
        var items = page.Rows
            .Select(row => LicenseNoticeProjections.ProjectAccountNotice(row, bySource.GetValueOrDefault(row.SourceId)))
            .ToArray();
        var nextCursor = page.HasMore && items.Length > 0 ? items[^1].NoticeId : (Guid?)null;
        return new AccountLicenseNoticesV1(
            LicenseNoticesV1.SchemaVersion,
            accountId,
            now,
            items,
            page.NextDueAt,
            nextCursor);
    }
}
