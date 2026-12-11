using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// Asks the merchant API to confirm the owners' consent to closing a scope, within a deadline no later than the
/// delegation's. A late answer, or a recovering retry whose review changed, is a temporary unavailability.
/// </summary>
public sealed class ClosureMerchantConsent(IMerchantClosureValidation merchant, ApplicationClock clock)
{
    public async Task<ErrorOr<ClosureValidatedV1>> RequireConsentAsync(
        (Guid Account, Guid Proposal) closure,
        ClosureTargetV1[] targets,
        Guid? actor,
        bool recovering,
        DateTimeOffset proofExpiresAt,
        CancellationToken ct)
    {
        var (account, proposal) = closure;
        var deadline = clock.Time.GetUtcNow().AddSeconds(8);
        if (proofExpiresAt < deadline)
        {
            deadline = proofExpiresAt;
        }

        var request = new ClosureValidationV1(account, proposal, Guid.NewGuid(), deadline, ShopClosureDigests.Digest(targets),
            targets, actor, recovering);
        var result = await merchant.CheckAsync(request, ct);
        if (clock.Time.GetUtcNow() >= deadline
            || (recovering && result.IsError && result.FirstError.Code == ShopClosuresV1.ReviewChangedCode))
        {
            return Errors.Closure.MerchantUnavailable;
        }

        return result;
    }
}
