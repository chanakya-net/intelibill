using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Names and references for billing accounts and orders a provider already holds ids for. The live grant is re-read
/// under lock and must allow the stated purpose; nothing is returned to a session that ended while the read waited.
/// </summary>
public sealed class ReadBillingDescriptorsQueryHandler(ISubscriptionStatusStore store, IBillingLookupReader reader,
    ApplicationClock session, BillingLookupClock clock)
{
    public Task<ErrorOr<BillingDescriptorPage>> Handle(ReadBillingDescriptorsQuery query, CancellationToken ct)
    {
        var (caller, request) = query;
        var sessionClock = session.Time;
        return store.InReportingTransactionAsync<BillingDescriptorPage>(async token =>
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

            if ((BillingLookupPages.Required(request.Purpose) & grant.Value.Capabilities) == 0)
            {
                return Errors.Reporting.AccessDenied;
            }

            if (request.Targets is not { Length: <= 100 } targets ||
                targets.Any(row => row is null || row.AccountId == Guid.Empty || row.OrderId == Guid.Empty))
            {
                return Errors.Reporting.InvalidPage;
            }

            var items = await reader.DescriptorsAsync(caller, request, clock.Time.GetUtcNow(), token);
            return sessionClock.GetUtcNow() < grant.Value.Deadline
                ? new BillingDescriptorPage(items)
                : Errors.Admin.SessionEnded;
        }, ct);
    }
}
