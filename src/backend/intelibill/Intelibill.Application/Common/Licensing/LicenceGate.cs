using AuthErrors = Intelibill.Application.Common.Errors.Errors.Auth;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Interfaces;
using ErrorOr;
using LicenceErrors = Intelibill.Application.Common.Errors.Errors.Licence;

namespace Intelibill.Application.Common.Licensing;

public static class LicenceGate
{
#pragma warning disable CA1062 // An explicit null guard on fence would change exception behavior.
    public static async Task<Error?> ReadTradingDenialAsync(this IShopLicenceFence fence, Guid shopId, CancellationToken ct)
    {
        var result = await fence.EnterAsync(shopId, LicenceAction.NewTrading, ct);
        if (result.IsError)
        {
            return result.FirstError;
        }

        return result.Value.Decision.EnforcedDenial();
    }
#pragma warning restore CA1062

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
#pragma warning disable CA1062 // An explicit null guard on fence would change exception behavior.
    public static async Task<ErrorOr<ShopLicenceLease>> EnterForSessionAsync(this IShopLicenceFence fence,
        ILiveSessionAuthority authority, SessionClaims? session, Guid userId, Guid shopId, LicenceAction action,
        CancellationToken ct)
    {
        if (await authority.SessionDenialAsync(session, userId, shopId, ct) is { } admissionDenial)
        {
            return admissionDenial;
        }

        var lease = await fence.EnterAsync(shopId, action, ct);
        if (await authority.SessionDenialAsync(session, userId, shopId, ct) is { } writeDenial)
        {
            return writeDenial;
        }

        return lease;
    }
#pragma warning restore CA1062
#pragma warning restore IB1004

#pragma warning disable CA1062 // An explicit null guard on authority would change exception behavior.
    public static async Task<Error?> SessionDenialAsync(this ILiveSessionAuthority authority,
        SessionClaims? session, Guid userId, Guid shopId, CancellationToken ct)
    {
        // Non-HTTP callers can explicitly pass null after checking actor authority independently.
        if (session is null)
        {
            return null;
        }

        return session.UserId == userId && session.ActiveShopId == shopId && await authority.IsValidAsync(session, ct)
            ? null
            : AuthErrors.SessionInvalidated;
    }
#pragma warning restore CA1062

    public static Error? ExistingSourceDenial(this LicenceDecision decision, DateTimeOffset sourceAt) =>
        decision.Enforced && decision.SourceCompletionCutoff is { } cutoff && sourceAt >= cutoff
            ? decision.OperatingRefusal ?? LicenceErrors.VerificationUnavailable
            : decision.EnforcedDenial();

    public static Error? EnforcedDenial(this LicenceDecision decision) =>
        decision is { Enforced: true, Outcome: LicenceOutcome.Blocked }
            ? decision.Denial ?? LicenceErrors.VerificationUnavailable
            : null;
}
