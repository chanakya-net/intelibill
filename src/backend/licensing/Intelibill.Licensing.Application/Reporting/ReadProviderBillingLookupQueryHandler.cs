using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// A provider billing lookup. The live grant is re-read under lock and must allow the stated purpose; nothing is
/// returned to a session that ended while the read waited.
/// </summary>
public sealed class ReadProviderBillingLookupQueryHandler(ISubscriptionStatusStore store, IBillingLookupReader reader,
    ReportingCursors cursors, ApplicationClock session, BillingLookupClock clock)
{
    public Task<ErrorOr<BillingLookupPageV1>> Handle(ReadProviderBillingLookupQuery query, CancellationToken ct)
    {
        var (caller, kind, account, request) = query;
        var sessionClock = session.Time;
        return store.InReportingTransactionAsync<BillingLookupPageV1>(async token =>
        {
            var grant = await ReportingReadScope.AuthorizeAccessAttentionAsync(store, sessionClock, caller, token);
            if (grant.IsError)
            {
                return grant.Errors;
            }

            if (request is null)
            {
                return Errors.Reporting.InvalidPage;
            }

            var allowed = BillingLookupPages.Required(request.Purpose);
            if ((allowed & grant.Value.Capabilities) == 0)
            {
                return Errors.Reporting.AccessDenied;
            }

            var scope = new BillingLookupScope(kind, request.Purpose!, account, caller.AdminId, caller.SessionId, true,
                (int)grant.Value.Capabilities);
            var page = await BillingLookupPages.ReadAsync(reader, cursors.Protector, clock, scope, request, token);
            return sessionClock.GetUtcNow() < grant.Value.Deadline ? page : Errors.Admin.SessionEnded;
        }, ct);
    }
}
