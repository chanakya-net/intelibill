using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

public sealed record PaymentConfirmationDocument(byte[] Content, string? Reference);

public sealed class ReadPaymentConfirmationHandler(IBillingDelegationAccess access, IManualPaymentStore admins,
    ICheckoutOrderStore orders, PaymentConfirmationReads reads)
{
    public Task<ErrorOr<PaymentConfirmationV1[]>> ListAsync(VerifiedBillingDelegation proof, Guid account, Guid order,
        Guid? after, CancellationToken ct) =>
        access.ExecuteAsync<PaymentConfirmationV1[]>(proof, async (_, token) =>
            await orders.MayAccessOrderAsync(account, order, proof.ActorId, token)
                ? await reads.ListAsync(account, order, after, token) : BillingDelegationErrors.Denied, ct);
    public Task<ErrorOr<PaymentConfirmationDocument>> DocumentAsync(VerifiedBillingDelegation proof, Guid account, Guid order,
        Guid id, CancellationToken ct) =>
        access.ExecuteAsync<PaymentConfirmationDocument>(proof, async (_, token) =>
            await orders.MayAccessOrderAsync(account, order, proof.ActorId, token)
                ? await reads.DocumentAsync(account, order, id, token) : BillingDelegationErrors.Denied, ct);
    public Task<ErrorOr<PaymentConfirmationV1[]>> ListAsync(AdminSessionCaller caller, Guid account, Guid order, Guid? after,
        CancellationToken ct) =>
        admins.InManualScopeAsync<PaymentConfirmationV1[]>(caller, account, order, false, false,
            (_, token) => reads.ListAsync(account, order, after, token), ct);
    public Task<ErrorOr<PaymentConfirmationDocument>> DocumentAsync(AdminSessionCaller caller, Guid account, Guid order,
        Guid id, CancellationToken ct) =>
        admins.InManualScopeAsync<PaymentConfirmationDocument>(caller, account, order, false, false,
            (_, token) => reads.DocumentAsync(account, order, id, token), ct);
}
