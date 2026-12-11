using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>The caller's own trial extension recorded under an operation key, for a Licensing Manager with recent MFA.</summary>
public sealed class RecoverTrialExtensionQueryHandler(ITrialExtensionStore store, SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<TrialExtensionResultV1>> Handle(RecoverTrialExtensionQuery query, CancellationToken ct)
    {
        var (caller, account, shop, operationKey) = query;
        return store.InTransactionAsync<TrialExtensionResultV1>(async token =>
        {
            if (await TrialExtensionAuthority.LockProviderAndAuthorizeAsync(store, clocks.Session, caller, true, token) is { } denied)
            {
                return denied;
            }

            await store.EnterAsync(caller.AdminId, account, token);
            var receipt = await store.ReadAsync(account, operationKey, token);
            return receipt is not null && receipt.AdminId == caller.AdminId && receipt.Result.ShopId == shop
                ? receipt.Result : Errors.TrialExtension.OperationNotFound;
        }, ct);
    }
}
