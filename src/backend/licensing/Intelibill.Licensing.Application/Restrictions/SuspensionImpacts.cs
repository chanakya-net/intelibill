using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>What suspending an account or a shop would affect, read for the preview and again under the account lock.</summary>
internal static class SuspensionImpacts
{
    internal static async Task<ErrorOr<SuspensionImpact>> ReadAsync(ISuspensionStore store, Guid account,
        SuspensionSelection selection, CancellationToken ct)
    {
        var name = await store.ReadAccountNameAsync(account, ct);
        if (name is null)
        {
            return Errors.Suspension.NotFound;
        }

        var shops = await store.ReadShopsAsync(account, selection.ShopId, ct);
        if (selection.ShopId is not null && shops.Count != 1)
        {
            return Errors.Suspension.NotFound;
        }

        var (version, active) = await store.ReadVersionAsync(account, selection.ShopId, ct);
        // Preserve the impact digest while keeping the validation property off the preview wire.
        var digest = RestrictionDigests.Hash(new
        {
            account,
            name,
            selection = new { selection.Scope, selection.ShopId, selection.IsValid },
            version,
            active,
            shops
        });
        return new SuspensionImpact(account, name, selection, version, active, shops, digest);
    }
}
