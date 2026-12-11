using ErrorOr;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>The review of one coverage transfer before approval, for a live Licensing Manager.</summary>
public sealed class PreviewCoverageTransferCommandHandler(ICoverageTransferApprovalStore store,
    ICoverageReplacementExceptionStore transactions, ApplicationClock clock)
{
    public Task<ErrorOr<TransferReview>> Handle(PreviewCoverageTransferCommand message, CancellationToken ct)
    {
        var (caller, source, transfer) = message;
        return transactions.InAdminTransactionAsync<TransferReview>(async token =>
        {
            if ((await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(transactions, clock.Time, caller, false, token)).Error
                is { } denied)
            {
                return denied;
            }

            await transactions.EnterAdminAsync(caller.AdminId, caller.SessionId, source, token);
            var result = await store.ReviewAsync(source, transfer, token);
            if ((await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(transactions, clock.Time, caller, false, token)).Error
                is { } ended)
            {
                return ended;
            }

            return result;
        }, ct);
    }
}
