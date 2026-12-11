using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Grants;

/// <summary>
/// Provider preview of dated complimentary access, for a live, MFA-enrolled administrator holding the persisted
/// Licensing Manager grant on a live session (recent MFA is not needed to preview).
/// </summary>
public sealed class PreviewComplimentaryGrantCommandHandler(IComplimentaryGrantStore store,
    ISubscriptionAccessFactsReader reader, SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<ComplimentaryGrantPreviewV1>> Handle(PreviewComplimentaryGrantCommand command, CancellationToken ct)
    {
        var (caller, account, draft) = command;
        return store.InTransactionAsync<ComplimentaryGrantPreviewV1>(async token =>
        {
            if (await ComplimentaryGrantAuthority.LockProviderAndAuthorizeAsync(store, clocks.Session, caller, recentMfa: false, token)
                is { } denied)
            {
                return denied;
            }

            var facts = draft is null ? null
                : ComplimentaryGrantFacts.From(draft.ShopIds, draft.StartsAt, draft.EndsAt, draft.MemberAllowance,
                    draft.Reason, draft.PaymentOrderId);
            if (account == Guid.Empty || facts is null)
            {
                return Errors.Grant.Invalid;
            }

            await store.EnterAsync(caller.AdminId, account, token);
            var instant = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
            var source = await ComplimentaryGrantSource.ReadAsync(store, reader, account, facts, instant, token);
            return source.IsError ? source.Errors : source.Value.Preview(account, facts);
        }, ct);
    }
}
