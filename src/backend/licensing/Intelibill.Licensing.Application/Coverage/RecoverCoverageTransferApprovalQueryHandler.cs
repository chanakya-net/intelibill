using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// The caller's own approval of a coverage transfer recorded under an operation key, for a live Licensing Manager with
/// recent MFA.
/// </summary>
public sealed class RecoverCoverageTransferApprovalQueryHandler(ICoverageTransferApprovalStore store,
    ICoverageReplacementExceptionStore transactions, ApplicationClock clock)
{
    public Task<ErrorOr<TransferApproval>> Handle(RecoverCoverageTransferApprovalQuery query, CancellationToken ct)
    {
        var (caller, source, transfer, key) = query;
        return transactions.InAdminTransactionAsync<TransferApproval>(async token =>
        {
            if ((await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(transactions, clock.Time, caller, true, token)).Error
                is { } denied)
            {
                return denied;
            }

            await transactions.EnterAdminAsync(caller.AdminId, caller.SessionId, source, token);
            ErrorOr<TransferApproval> result = await store.LookupAsync(source, key, token) is { } prior
                && prior.Actor == caller.AdminId && prior.Approval.TransferId == transfer
                    ? prior.Approval : Errors.Coverage.TransferNotFound;
            if ((await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(transactions, clock.Time, caller, true, token)).Error
                is { } ended)
            {
                return ended;
            }

            return result;
        }, ct);
    }
}
