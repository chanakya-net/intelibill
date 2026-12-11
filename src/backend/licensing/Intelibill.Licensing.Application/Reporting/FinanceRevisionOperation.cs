using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// The finance revision the finance updates hub pushes to Billing administrators. The live grant is re-read under lock
/// and must include Finance; nothing is returned to a session that ended while the read waited.
/// </summary>
public sealed class FinanceRevisionOperation(ISubscriptionStatusStore store, IBillingLookupReader reader, ApplicationClock clock)
{
    public Task<ErrorOr<long>> FinanceRevisionAsync(AdminSessionCaller caller, CancellationToken ct) =>
        store.InReportingTransactionAsync<long>(async token =>
        {
            var grant = await ReportingReadScope.AuthorizeUntilAsync(store, clock.Time, caller, token);
            if (grant.IsError)
            {
                return grant.Errors;
            }

            if (!grant.Value.Partitions.Contains(ReportingPartitions.Finance))
            {
                return Errors.Reporting.FinanceDenied;
            }

            var revision = await reader.FinanceRevisionAsync(caller, token);
            return clock.Time.GetUtcNow() < grant.Value.Deadline ? revision : Errors.Admin.SessionEnded;
        }, ct);
}
