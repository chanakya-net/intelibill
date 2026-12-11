using ErrorOr;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>The coverage transfers an account is the source of, for a live Licensing Manager.</summary>
public sealed class ListCoverageTransfersQueryHandler(ICoverageTransferApprovalStore store, ICoverageReplacementExceptionStore transactions,
    ApplicationClock clock)
{
    public Task<ErrorOr<TransferSummary[]>> Handle(ListCoverageTransfersQuery message, CancellationToken ct)
    {
        var (caller, source) = message;
        return transactions.InAdminTransactionAsync<TransferSummary[]>(async token =>
        {
            if ((await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(transactions, clock.Time, caller, false, token)).Error
                is { } denied)
            {
                return denied;
            }

            await transactions.EnterAdminAsync(caller.AdminId, caller.SessionId, source, token);
            var result = await store.ListAdminAsync(source, token);
            if ((await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(transactions, clock.Time, caller, false, token)).Error
                is { } ended)
            {
                return ended;
            }

            return result;
        }, ct);
    }
}
