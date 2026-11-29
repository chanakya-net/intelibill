using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Trials;

public sealed record TrialExtensionShop(string ShopName, Guid AffiliationRequestId);
public sealed record TrialExtensionOverlap(Guid ShopId, DateTimeOffset StartsAt, DateTimeOffset EndsAt);
/// <summary>
/// The trial an extension continues, read under the account fence and the shop's trial lock: its term, the end the
/// next extension must start from (the latest extension's end, else the original end), whether a paid fulfilment has
/// converted it and whether the shop is still affiliated to the account outside any paid term.
/// </summary>
public sealed record TrialExtensionBase(Guid TermId, DateTimeOffset CurrentEndsAt, bool Converted, bool Unpaid);
public sealed record TrialExtensionReceipt(TrialExtensionResultV1 Result, Guid AdminId, Guid SessionId, string PayloadDigest);

public interface ITrialExtensionStore
{
    Task<ErrorOr<T>> InTransactionAsync<T>(Func<CancellationToken, Task<ErrorOr<T>>> operation, CancellationToken ct);
    Task<(AdminIdentity? Actor, AdminSession? Session)> LockProviderAsync(AdminSessionCaller caller, CancellationToken ct);
    Task EnterAsync(Guid adminId, Guid account, CancellationToken ct);
    Task LockAccountAsync(Guid account, CancellationToken ct);
    /// <summary>The shop's trial lock (<c>'t' || shop_id</c>), shared with trial delivery; taken after the account fence.</summary>
    Task LockTrialAsync(Guid shop, CancellationToken ct);
    Task<TrialExtensionBase?> ReadBaseAsync(Guid account, Guid shop, CancellationToken ct);
    Task<long> ReadVersionAsync(Guid account, Guid shop, CancellationToken ct);
    Task<TrialExtensionShop?> ReadShopAsync(Guid account, Guid shop, CancellationToken ct);
    Task<IReadOnlyList<TrialExtensionOverlap>> ReadOverlapsAsync(Guid account, Guid shop, TrialInterval interval, CancellationToken ct);
    Task<TrialExtensionReceipt?> ReadAsync(Guid account, Guid key, CancellationToken ct);
    Task SaveAsync(TrialExtensionReceipt receipt, DateTimeOffset previousEnd, DateTimeOffset newEnd, CancellationToken ct);
}
