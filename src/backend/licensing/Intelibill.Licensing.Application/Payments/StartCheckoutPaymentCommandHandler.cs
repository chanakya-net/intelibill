using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

public sealed record CheckoutPaymentStart(CheckoutPaymentV1 Payment, bool Created);

/// <summary>
/// Commits the pinned attempt intention (delegation transaction, account lock), then asks the gateway for a
/// checkout session with no transaction open, then records the session in a short attempt-scoped transaction.
/// A replayed key never dispatches again.
/// </summary>
public sealed class StartCheckoutPaymentCommandHandler(
    IBillingDelegationAccess access,
    ICheckoutOrderStore orders,
    IPaymentStore store,
    IPaymentGatewayResolver gateways,
    CheckoutPaymentStatusReader status,
    CheckoutClock clock,
    IPaymentProviderSelection selection)
{
    public async Task<ErrorOr<CheckoutPaymentStart>> Handle(StartCheckoutPaymentCommand message, CancellationToken ct)
    {
        var (proof, account, order, request) = message;
        var begun = await access.ExecuteAsync<(StoredPaymentAttempt Attempt, bool Created)>(proof,
            (_, token) => BeginAsync(proof, account, order, request, token), ct);
        if (begun.IsError)
        {
            return begun.Errors;
        }

        var (attempt, created) = begun.Value;
        if (created)
        {
            await DispatchAsync(attempt, ct);
        }

        var read = await store.InAttemptScopeAsync(account, attempt.AttemptId, false,
            token => status.ReadAsync(account, order, token), ct);
        return read.IsError ? read.Errors : new CheckoutPaymentStart(read.Value, created);
    }

    private async Task<ErrorOr<(StoredPaymentAttempt, bool)>> BeginAsync(VerifiedBillingDelegation proof, Guid account,
        Guid order, StartCheckoutPaymentV1 request, CancellationToken ct)
    {
        if (!request.IsValid())
        {
            return Errors.Billing.CheckoutPaymentRequestInvalid;
        }

        if (await orders.FindAsync(account, order, false, ct) is not { Quote: var quote })
        {
            return Errors.Billing.CheckoutNotFound;
        }

        if (!await orders.MayAccessQuoteAsync(quote, proof.ActorId, ct))
        {
            return Errors.Billing.AccountAccessDenied;
        }

        var hash = CheckoutPaymentsV1.StartHash(order, request);
        if (await store.FindAttemptAsync(account, request.OperationKey, true, ct) is { } prior)
        {
            return prior.ActorId == proof.ActorId && prior.RequestHash == hash && prior.OrderId == order
                ? (prior, false) : Errors.Billing.OperationPayloadMismatch;
        }

        var refusal = await RefuseAsync(account, quote, request, ct);
        if (refusal is { } error)
        {
            return error;
        }

        var selected = await selection.SelectedAsync(true, ct);
        if (selected.Pin is not { } pin || gateways.ForPin(pin) is not { } gateway || gateway.Pin != pin)
        {
            return Errors.Billing.PaymentUnavailable;
        }

        if (quote.Increase is { } change && (change.RoutingRevision != selected.Revision ||
            change.PinHash != Subscriptions.CapacityChangeQuoteFactory.PinHash(pin)))
        {
            return Errors.Billing.CheckoutSourceChanged;
        }
        // An amount the provider cannot take is refused before an attempt row would make the quote unrecoverable.
        if (!gateway.SupportsAmount(quote.AmountPaise, quote.Currency))
        {
            return Errors.Billing.PaymentUnsupported;
        }

        var now = BillingAccountRules.StorageInstant(clock.Time.GetUtcNow());
        if (now >= quote.ExpiresAt || !CheckoutRenewalPolicy.WindowOpen(quote, now))
        {
            return Errors.Billing.CheckoutExpired;
        }

        var attempt = new NewPaymentAttempt(Guid.NewGuid(), account, order, request.OperationKey, hash, proof.ReplayId,
            gateway.Pin, quote.AmountPaise, quote.Currency, quote.SnapshotHash, now, selected.Revision > 0 ? selected.Revision : null);
        await store.InsertAttemptAsync(attempt, ct);
        var stored = (await store.FindAttemptAsync(account, attempt.AttemptId, false, ct))!;
        await store.UseAttemptAsync(stored.AttemptId, ct);
        await store.AppendEventAsync(stored, PaymentEventKinds.AttemptStarted, proof.ActorId, now, ct);
        return (stored, true);
    }

    private async Task<Error?> RefuseAsync(Guid account, CheckoutQuoteV1 quote, StartCheckoutPaymentV1 request,
        CancellationToken ct)
    {
        if (quote.Acceptance is null)
        {
            return Errors.Billing.PaymentNotAccepted;
        }

        if (quote.Revision != request.ExpectedRevision || quote.SnapshotHash != request.SnapshotHash)
        {
            return Errors.Billing.CheckoutSourceChanged;
        }

        if (await store.ManualVerifiedAtAsync(account, quote.OrderId, ct) is not null ||
            await store.FindOrderAttemptAsync(account, quote.OrderId, ct) is not null ||
            await store.HasOverlappingPaymentAsync(account, quote.OrderId, ct))
        {
            return Errors.Billing.PaymentAlreadyStarted;
        }

        if (!CheckoutPaymentStatusReader.Startable(quote))
        {
            return Errors.Billing.PaymentUnsupported;
        }

        var now = BillingAccountRules.StorageInstant(clock.Time.GetUtcNow());
        if (!await CheckoutRenewalPolicy.SourceIsCurrentAsync(orders, quote, now, ct))
        {
            return Errors.Billing.CheckoutSourceChanged;
        }

        return null;
    }

    private async Task DispatchAsync(StoredPaymentAttempt attempt, CancellationToken ct)
    {
        if (gateways.ForPin(attempt.Pin) is not { } gateway || gateway.Pin != attempt.Pin)
        {
            await store.InAttemptScopeAsync<Success>(attempt.AccountId, attempt.AttemptId, true, async token =>
            {
                await store.RecordRoutingAsync(attempt, PaymentRouting.Blocker(gateways, attempt.Pin),
                    BillingAccountRules.StorageInstant(clock.Time.GetUtcNow()), token);
                return Result.Success;
            }, ct);
            return;
        }
        var session = await PaymentGatewayCall.RunAsync(token => gateway.CreateCheckoutAsync(
            ReconcilePaymentOperation.Request(attempt), token), ct);
        if (session is not { Outcome: GatewayOutcome.Succeeded, Value: { } value } ||
            !ReconcilePaymentOperation.ValidSession(value))
        {
            return;
        }

        await store.InAttemptScopeAsync<Success>(attempt.AccountId, attempt.AttemptId, true, async token =>
        {
            var at = BillingAccountRules.StorageInstant(clock.Time.GetUtcNow());
            if (await store.RecordSessionAsync(attempt, value, at, token))
            {
                await store.AppendEventAsync(attempt, PaymentEventKinds.SessionRecorded, null, at, token);
            }

            return Result.Success;
        }, ct);
    }
}
