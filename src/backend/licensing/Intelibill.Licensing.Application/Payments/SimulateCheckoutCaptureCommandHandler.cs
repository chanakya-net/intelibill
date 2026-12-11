using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Local simulator only: records a full capture on the simulated provider. It grants nothing by itself.</summary>
public sealed class SimulateCheckoutCaptureCommandHandler(IBillingDelegationAccess access, IPaymentStore store,
    IPaymentGatewayResolver gateways, CheckoutPaymentStatusReader status, CheckoutClock clock)
{
    public async Task<ErrorOr<CheckoutPaymentV1>> Handle(SimulateCheckoutCaptureCommand message, CancellationToken ct)
    {
        var (proof, account, order, attemptId, request) = message;
        var found = await access.ExecuteAsync<StoredPaymentAttempt>(proof, async (_, token) =>
        {
            if (!await status.MayAccessOrderAsync(account, order, proof.ActorId, token))
            {
                return Errors.Billing.AccountAccessDenied;
            }

            if (!request.IsValid())
            {
                return Errors.Billing.CheckoutPaymentRequestInvalid;
            }

            if (await store.FindAttemptAsync(account, attemptId, false, token) is not { ProviderOrderReference: not null } attempt ||
                attempt.OrderId != order)
            {
                return Errors.Billing.PaymentNotFound;
            }

            if (request.Outcome != "Captured" && !await store.HasVerifiedPaymentAsync(attemptId, token))
            {
                await store.UseAttemptAsync(attemptId, token);
                await store.AppendEventAsync(attempt, PaymentEventKinds.VerificationRequested, proof.ActorId,
                    BillingAccountRules.StorageInstant(clock.Time.GetUtcNow()), token);
            }
            return attempt;
        }, ct);
        if (found.IsError)
        {
            return found.Errors;
        }

        if (gateways.ForPin(found.Value.Pin) is not IPaymentSimulator simulator)
        {
            return Errors.Billing.PaymentUnavailable;
        }

        await simulator.SimulateAsync(found.Value.ProviderOrderReference!, request.Outcome, ct);
        return await store.InAttemptScopeAsync(account, attemptId, false, token => status.ReadAsync(account, order, token), ct);
    }
}
