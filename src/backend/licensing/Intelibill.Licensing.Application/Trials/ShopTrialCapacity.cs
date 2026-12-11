using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>The trial interval and the account trial cap, as the trial preview and the consent delivery both judge them.</summary>
internal static class ShopTrialCapacity
{
    internal static TrialInterval Interval(DateTimeOffset start) => new(start, start.AddDays(ShopTrialsV1.DurationDays));

    internal static async Task<string?> ReasonAsync(ITrialStore store, TrialAffiliation affiliation, ShopTrialPolicyV1 policy,
        TrialInterval interval, CancellationToken ct) =>
        TrialEligibilityPolicy.HasCapacity(await store.ReadOverlapsAsync(affiliation.AccountId, interval, ct),
            interval, policy.AccountTrialCap) ? null : "AccountCap";
}
