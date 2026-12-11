using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Unit.Tests;

/// <summary>An in-memory store with the creation fence of the real one: the first insert of an account id wins.</summary>
internal sealed class FakeBillingAccountStore : IBillingAccountStore
{
    private readonly Dictionary<Guid, BillingAccount> accounts = [];

    public int Inserts { get; private set; }

    public IReadOnlyCollection<BillingAccount> Accounts => accounts.Values;

    public Task<bool> TryCreateAsync(BillingAccount account, BillingAccountMember owner, CancellationToken cancellationToken)
    {
        if (!accounts.TryAdd(account.Id, account))
        {
            return Task.FromResult(false);
        }

        Inserts++;
        return Task.FromResult(true);
    }

    public Task<StoredBillingAccount?> FindAsync(Guid accountId, Guid actorId, CancellationToken cancellationToken)
    {
        if (!accounts.TryGetValue(accountId, out var account))
        {
            return Task.FromResult<StoredBillingAccount?>(null);
        }

        var stored = new StoredBillingAccount(
            account.Id, account.Name, account.CreatedByMerchantUserId, account.CreationRequestHash, account.CreatedAt,
            BillingAccountRole.Owner, "FIXTURE-REF");
        return Task.FromResult<StoredBillingAccount?>(stored);
    }

    public Task<IReadOnlyList<Guid>> ListActorAccountIdsAsync(
        Guid actorId,
        Guid? after,
        int limit,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
