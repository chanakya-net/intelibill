using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

public sealed record CreatedBillingAccount(BillingAccountV1 Account, bool Created);

/// <summary>
/// Explicit creation of a billing account whose only owner is the verified actor. A retry with the same
/// operation key and name answers the same account; the account identifier is the idempotency fence.
/// </summary>
public sealed class CreateBillingAccountCommandHandler(
    IBillingDelegationAccess access, IBillingAccountStore store, ApplicationClock clock)
{
    public async Task<ErrorOr<CreatedBillingAccount>> Handle(CreateBillingAccountCommand message,
        CancellationToken cancellationToken)
    {
        var (delegation, request) = message;
        if (request.OperationKey == Guid.Empty)
        {
            return Errors.Billing.OperationKeyInvalid;
        }

        if (BillingAccountRules.NormalizeName(request.Name) is not { } name)
        {
            return Errors.Billing.AccountNameInvalid;
        }

        return await access.ExecuteAsync(delegation,
            (scope, token) => CreateAsync(scope, request.OperationKey, name, token), cancellationToken);
    }

    private async Task<ErrorOr<CreatedBillingAccount>> CreateAsync(IBillingDelegationScope scope, Guid operationKey,
        string name, CancellationToken cancellationToken)
    {
        var accountId = BillingAccountRules.DeriveAccountId(scope.ActorId, operationKey);
        var hash = BillingAccountRules.RequestHash(name);
        await scope.UseAccountAsync(accountId, cancellationToken);
        var (account, owner) = BillingAccount.Create(accountId, name, scope.ActorId, operationKey, hash,
            BillingAccountRules.StorageInstant(clock.Time.GetUtcNow()));
        var created = await store.TryCreateAsync(account, owner, cancellationToken);

        var existing = await store.FindAsync(accountId, scope.ActorId, cancellationToken);
        if (existing is null || existing.CreatedByMerchantUserId != scope.ActorId)
        {
            return Errors.Billing.AccountAccessDenied;
        }

        if (!existing.CreationRequestHash.AsSpan().SequenceEqual(hash))
        {
            return Errors.Billing.OperationPayloadMismatch;
        }

        return new CreatedBillingAccount(ToContract(existing), created);
    }

    internal static BillingAccountV1 ToContract(StoredBillingAccount account) =>
        new(account.Id, account.Name, BillingAccountRules.RoleName(account.Role), account.CreatedAt, account.Reference);
}
