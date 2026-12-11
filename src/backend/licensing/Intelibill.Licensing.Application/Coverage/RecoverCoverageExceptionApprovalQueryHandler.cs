using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// The caller's own approval of an early coverage-replacement exception recorded under an operation key, for a live
/// Licensing Manager with recent MFA.
/// </summary>
public sealed class RecoverCoverageExceptionApprovalQueryHandler(ICoverageReplacementExceptionStore store,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<AdminCoverageExceptionApprovalV1>> Handle(RecoverCoverageExceptionApprovalQuery query,
        CancellationToken ct)
    {
        var (caller, account, exceptionId, operationKey) = query;
        return store.InAdminTransactionAsync<AdminCoverageExceptionApprovalV1>(async token =>
        {
            if (await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(store, clocks.Session, caller, recentMfa: true, token)
                is { Error: { } denied })
            {
                return denied;
            }

            if (account == Guid.Empty || exceptionId == Guid.Empty || operationKey == Guid.Empty)
            {
                return Errors.Coverage.ExceptionNotFound;
            }

            await store.EnterAdminAsync(caller.AdminId, caller.SessionId, account, token);
            var now = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
            var prior = await store.FindApprovalByKeyAsync(account, operationKey, now, token);
            return prior is not null && prior.AdminId == caller.AdminId && prior.ExceptionId == exceptionId
                ? prior.View : Errors.Coverage.ExceptionNotFound;
        }, ct);
    }
}
