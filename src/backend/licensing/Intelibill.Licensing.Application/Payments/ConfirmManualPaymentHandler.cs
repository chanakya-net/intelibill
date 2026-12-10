using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.BillingAccounts;

namespace Intelibill.Licensing.Application.Payments;

public sealed class ConfirmManualPaymentHandler(IManualPaymentStore store, IPaymentStore payments, ManualPaymentInputs inputs,
    IManualPaymentEvidence evidence, FulfilPaidOrderHandler fulfilment,
    CheckoutPaymentStatusReader status, IPaymentReviewStore reviews, IPaymentConfirmationStore confirmations,
    Changes.ApplyCapacityIncreaseHandler increases, Changes.IScheduledCapacityReductionStore reductions, TimeProvider clock)
{
    public Task<ErrorOr<ManualPaymentView>> ReadAsync(AdminSessionCaller caller, Guid account, Guid order,
        Guid? after, CancellationToken ct) => store.InManualScopeAsync<ManualPaymentView>(caller, account, order,
        false, false, async (_, token) =>
        {
            if (await inputs.AcceptedOrderAsync(account, order, token) is not { } quote) return ManualPaymentErrors.Missing;
            var payment = await status.ReadAsync(account, order, token);
            if (payment.IsError) return payment.Errors;
            return new ManualPaymentView(await inputs.OrderViewAsync(quote, after, token), evidence.Account, payment.Value,
                await store.OnlineFundsNeedReviewAsync(account, order, token), await store.ListManualAsync(account, order, token));
        }, ct);

    public Task<ErrorOr<ManualPaymentPreview>> PreviewAsync(AdminSessionCaller caller, Guid account, Guid order,
        ConfirmManualPayment? command, CancellationToken ct) => store.InManualScopeAsync<ManualPaymentPreview>(
        caller, account, order, false, true, async (_, token) =>
        {
            var input = await inputs.ValidateAsync(account, order, command, token);
            if (input.IsError) return input.Errors;
            var (quote, receiving, _) = input.Value;
            var decision = await fulfilment.DecideAsync(quote, BillingAccountRules.StorageInstant(command!.ReceivedAt), token);
            return new ManualPaymentPreview(await inputs.OrderViewAsync(quote, null, token), receiving,
                command!.ReceivedAt, decision.Reduction is not null ? "ReductionPending"
                    : decision.Increase is not null ? "CapacityPending" : decision.ReviewReason,
                decision.Term?.StartsAt, decision.Term?.EndsAt);
        }, ct);

    public Task<ErrorOr<ManualPaymentOutcome>> ConfirmAsync(AdminSessionCaller caller, Guid account, Guid order,
        ConfirmManualPayment? command, CancellationToken ct) => store.InManualScopeAsync<ManualPaymentOutcome>(
        caller, account, order, true, true, (mfa, token) => ConfirmLockedAsync(caller, account, order, command, mfa, token), ct);

    public Task<ErrorOr<ManualPaymentReceipt>> RecoverAsync(AdminSessionCaller caller, Guid account, Guid order,
        Guid key, CancellationToken ct) => store.InManualScopeAsync<ManualPaymentReceipt>(caller, account, order,
        true, false, async (_, token) =>
        {
            var prior = await store.FindManualAsync(account, key, true, token);
            return prior is not null && prior.OrderId == order && prior.Receipt.AdminId == caller.AdminId
                ? prior.Receipt : ManualPaymentErrors.OperationMissing;
        }, ct);

    public Task<ErrorOr<ManualPaymentEvidenceDetails>> EvidenceAsync(AdminSessionCaller caller, Guid account, Guid order,
        Guid receipt, CancellationToken ct) => store.InManualScopeAsync<ManualPaymentEvidenceDetails>(caller, account, order,
        true, false, async (_, token) =>
        {
            var stored = await store.FindManualAsync(account, receipt, false, token);
            return stored?.OrderId == order ? evidence.Read(account, stored) : ManualPaymentErrors.OperationMissing;
        }, ct);

    private async Task<ErrorOr<ManualPaymentOutcome>> ConfirmLockedAsync(AdminSessionCaller caller, Guid account,
        Guid order, ConfirmManualPayment? command, DateTimeOffset mfa, CancellationToken ct)
    {
        if (command is null || command.OperationKey == Guid.Empty) return ManualPaymentErrors.Invalid;
        if (await store.FindManualAsync(account, command.OperationKey, true, ct) is { } prior)
        {
            if (prior.OrderId != order || prior.Receipt.AdminId != caller.AdminId || !evidence.Matches(account, prior, command))
                return ManualPaymentErrors.PayloadMismatch;
            if (prior.Receipt.ReviewReason == "RestorationPending")
            {
                await store.UseManualReceiptAsync(prior.Receipt.ReceiptId, ct);
                var retried = await fulfilment.RetryLockedAsync(account, order, null, prior.Receipt.ReceiptId, ct);
                if (retried.IsError)
                    return retried.Errors;
            }
            return new ManualPaymentOutcome(prior.Receipt, false);
        }
        if (!command.Verified) return ManualPaymentErrors.Invalid;
        var input = await inputs.ValidateAsync(account, order, command, ct);
        if (input.IsError) return input.Errors;

        var (quote, receiving, digest) = input.Value;
        var decision = await fulfilment.DecideAsync(quote, BillingAccountRules.StorageInstant(command.ReceivedAt), ct);
        var id = Guid.NewGuid();
        var receipt = new ManualPaymentReceipt(id, command.OperationKey, caller.AdminId, mfa,
            BillingAccountRules.StorageInstant(command.ReceivedAt), BillingAccountRules.StorageInstant(clock.GetUtcNow()),
            quote.AmountPaise, quote.Currency, receiving.Id, receiving.ConfigurationVersion, receiving.EvidencePolicyVersion,
            receiving.Environment, decision.Reduction is not null ? "ReductionPending"
                : decision.Increase is not null ? "CapacityPending" : decision.ReviewReason, decision.Term?.TermId);
        await store.SaveManualAsync(account, order, caller, command, receipt, digest,
            evidence.Protect(account, order, id, command), ct);
        if (decision.Increase is { } change)
            await increases.FundAsync(change, null, id, ct);
        else if (decision.Reduction is { } funding)
            await reductions.FundAsync(funding, null, id, receipt.VerifiedAt, ct);
        else if (decision.Term is null)
            await reviews.RecordManualAsync(account, order, receipt, ct);
        if (decision.Hold is { } hold)
            await payments.RecordRestorationHoldAsync(account, order, null, id, receipt.ReceivedAt, hold, ct);
        if (decision.Term is not null)
        {
            var fulfilled = await fulfilment.FulfilAsync(quote, decision, null, id, ct);
            if (fulfilled.IsError)
                return fulfilled.Errors;
        }
        await confirmations.IssueAsync(account, order, null, id, receipt.VerifiedAt, ct);
        var issued = await store.FindManualAsync(account, id, false, ct);
        return issued is null ? ManualPaymentErrors.Missing : new ManualPaymentOutcome(receipt with { Reference = issued.Receipt.Reference }, true);
    }
}
