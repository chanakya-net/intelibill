using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>
/// Previews approving one refund request under live payment authority and recent MFA: the amount it would reserve and
/// its access impact, without writing.
/// </summary>
public sealed class PreviewRefundApprovalCommandHandler(IManualPaymentStore admins, IRefundApprovalStore store,
    RefundApprovalReviews reviews)
{
    public Task<ErrorOr<RefundApprovalPreview>> Handle(PreviewRefundApprovalCommand message, CancellationToken ct)
    {
        var (caller, account, request, command) = message;
        return admins.InManualScopeAsync<RefundApprovalPreview>(caller, (account, Guid.Empty), recentMfa: true,
            lockAccount: command?.Treatment is RefundApprovalRules.EndAt or RefundApprovalRules.TermAdjustment,
            async (_, token) =>
            {
                if (command is null || command.AmountPaise is <= 0 or > CheckoutOrdersV1.MaxPaise
                    || !RefundApprovalRules.HasDates(command.Treatment, command.EffectiveAt))
                {
                    return Errors.Refund.ApprovalInvalid;
                }

                if (await store.SourceAsync(account, request, token) is not { } source)
                {
                    return Errors.Refund.RequestNotFound;
                }

                if (source.Decided)
                {
                    return Errors.Refund.AlreadyDecided;
                }

                return await reviews.ReviewAsync(source, (command.AmountPaise, command.Treatment!, command.EffectiveAt), token);
            }, ct);
    }
}
