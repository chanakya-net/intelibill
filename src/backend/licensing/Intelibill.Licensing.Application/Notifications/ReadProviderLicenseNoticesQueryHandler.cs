using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// The provider preview of an account's licence notices, keeping the full immutable schedule history, for a live
/// Support, Billing or Licensing Manager; commercial detail only for Billing or Licensing Manager. Strictly read-only.
/// </summary>
public sealed class ReadProviderLicenseNoticesQueryHandler(
    ISubscriptionStatusStore statusStore,
    ILicenseNoticeReader reader,
    SubscriptionStatusClocks clocks)
{
    private const AdminCapability Readers =
        AdminCapability.Support | AdminCapability.Billing | AdminCapability.LicensingManager;

    private const AdminCapability CommercialReaders =
        AdminCapability.Billing | AdminCapability.LicensingManager;

    public Task<ErrorOr<ProviderNotificationsPageV1>> Handle(ReadProviderLicenseNoticesQuery query, CancellationToken ct)
    {
        var (caller, accountId, after) = query;
        return statusStore.InProviderTransactionAsync<ProviderNotificationsPageV1>(async token =>
        {
            if (accountId == Guid.Empty || after == Guid.Empty)
            {
                return Errors.Notifications.InvalidCursor;
            }

            var grant = await AuthorizeProviderAsync(caller, token);
            if (grant.IsError)
            {
                return grant.Errors;
            }

            await statusStore.UseAccountAsync(accountId, token);
            var now = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
            var page = await reader.ReadProviderAccountJobsAsync(
                accountId,
                grant.Value,
                after,
                LicenseNoticesV1.PageSize,
                token);
            if (page.IsError)
            {
                return page.Errors;
            }

            var commercial = grant.Value;
            var items = page.Value.Rows
                .Select(row => LicenseNoticeProjections.ProjectProviderItem(row, now, commercial))
                .ToArray();
            var nextCursor = page.Value.HasMore && items.Length > 0 ? items[^1].JobId : (Guid?)null;
            return new ProviderNotificationsPageV1(
                LicenseNoticesV1.SchemaVersion,
                accountId,
                now,
                commercial,
                items,
                nextCursor);
        }, ct);
    }

    private async Task<ErrorOr<bool>> AuthorizeProviderAsync(AdminSessionCaller caller, CancellationToken ct)
    {
        var (actor, session) = await statusStore.LockProviderForReadAsync(caller, ct);
        var now = clocks.Session.GetUtcNow();
        if (session is null
            || now >= caller.AccessExpiresAt
            || !session.IsLiveAt(now)
            || actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
        {
            return Errors.Admin.SessionEnded;
        }

        if ((actor.Capabilities & Readers) == 0)
        {
            return Errors.Status.AccessDenied;
        }

        return (actor.Capabilities & CommercialReaders) != 0;
    }
}
