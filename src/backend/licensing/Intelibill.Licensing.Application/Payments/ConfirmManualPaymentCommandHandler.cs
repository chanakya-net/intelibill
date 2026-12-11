using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// Confirms an offline payment for an accepted order under live payment authority and recent MFA. An exact replay
/// answers with the saved receipt; the receipt funds the order's term, capacity change or review case.
/// </summary>
public sealed class ConfirmManualPaymentCommandHandler(IManualPaymentStore store, IPaymentStore payments,
    ManualPaymentInputs inputs, IManualPaymentEvidence evidence, FulfilPaidOrderOperation fulfilment, IPaymentReviewStore reviews,
    IPaymentConfirmationStore confirmations, Changes.ApplyCapacityIncreaseOperation increases,
    Changes.IScheduledCapacityReductionStore reductions, CheckoutClock clock)
{
    public Task<ErrorOr<ManualPaymentOutcome>> Handle(ConfirmManualPaymentCommand message, CancellationToken ct)
    {
        var (caller, account, order, command) = message;
        return store.InManualScopeAsync<ManualPaymentOutcome>(caller, (account, order), true, true,
            (mfa, token) => ConfirmLockedAsync(caller, account, order, command, mfa, token), ct);
    }

    private async Task<ErrorOr<ManualPaymentOutcome>> ReplayManualAsync(
        AdminSessionCaller caller,
        Guid account,
        Guid order,
        ConfirmManualPayment command,
        StoredManualReceipt prior,
        CancellationToken ct)
    {
        if (prior.OrderId != order || prior.Receipt.AdminId != caller.AdminId || !evidence.Matches(account, prior, command))
        {
            return Errors.ManualPayment.PayloadMismatch;
        }

        if (prior.Receipt.ReviewReason == "RestorationPending")
        {
            await store.UseManualReceiptAsync(prior.Receipt.ReceiptId, ct);
            var retried = await fulfilment.RetryLockedAsync(account, order, null, prior.Receipt.ReceiptId, ct);
            if (retried.IsError)
            {
                return retried.Errors;
            }
        }
        return new ManualPaymentOutcome(prior.Receipt, false);
    }

    private async Task<ErrorOr<ManualPaymentOutcome>> ConfirmLockedAsync(AdminSessionCaller caller, Guid account,
        Guid order, ConfirmManualPayment? command, DateTimeOffset mfa, CancellationToken ct)
    {
        if (command is null || command.OperationKey == Guid.Empty)
        {
            return Errors.ManualPayment.Invalid;
        }

        if (await store.FindManualAsync(account, command.OperationKey, true, ct) is { } prior)
        {
            return await ReplayManualAsync(caller, account, order, command, prior, ct);
        }
        if (!command.Verified)
        {
            return Errors.ManualPayment.Invalid;
        }

        var input = await inputs.ValidateAsync(account, order, command, ct);
        if (input.IsError)
        {
            return input.Errors;
        }

        var (quote, receiving, digest) = input.Value;
        var decision = await fulfilment.DecideAsync(quote, BillingAccountRules.StorageInstant(command.ReceivedAt), ct);
        var id = Guid.NewGuid();
        var receipt = new ManualPaymentReceipt(id, command.OperationKey, caller.AdminId, mfa,
            BillingAccountRules.StorageInstant(command.ReceivedAt), BillingAccountRules.StorageInstant(clock.Time.GetUtcNow()),
            quote.AmountPaise, quote.Currency, receiving.Id, receiving.ConfigurationVersion, receiving.EvidencePolicyVersion,
            receiving.Environment, decision.Reduction is not null ? "ReductionPending"
                : decision.Increase is not null ? "CapacityPending" : decision.ReviewReason, decision.Term?.TermId);
        await store.SaveManualAsync(
            (account, order),
            caller,
            command,
            receipt,
            (digest, evidence.Protect(account, order, id, command)),
            ct);
        if (decision.Increase is { } change)
        {
            await increases.FundAsync(change, null, id, ct);
        }
        else if (decision.Reduction is { } funding)
        {
            await reductions.FundAsync(funding, null, id, receipt.VerifiedAt, ct);
        }
        else if (decision.Term is null)
        {
            await reviews.RecordManualAsync(account, order, receipt, ct);
        }

        if (decision.Hold is { } hold)
        {
            await payments.RecordRestorationHoldAsync(account, order, (null, id), receipt.ReceivedAt, hold, ct);
        }

        if (decision.Term is not null)
        {
            var fulfilled = await fulfilment.FulfilAsync(quote, decision, null, id, ct);
            if (fulfilled.IsError)
            {
                return fulfilled.Errors;
            }
        }
        await confirmations.IssueAsync(account, order, null, id, receipt.VerifiedAt, ct);
        var issued = await store.FindManualAsync(account, id, false, ct);
        return issued is null
            ? Errors.ManualPayment.OrderNotFound
            : new ManualPaymentOutcome(receipt with { Reference = issued.Receipt.Reference }, true);
    }
}
