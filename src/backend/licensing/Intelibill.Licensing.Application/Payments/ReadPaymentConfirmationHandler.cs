using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

public sealed record PaymentConfirmationDocument(byte[] Content, string? Reference);

public sealed class ReadPaymentConfirmationHandler(IBillingDelegationAccess access, IManualPaymentStore admins,
    ICheckoutOrderStore orders, IPaymentConfirmationStore confirmations)
{
    public Task<ErrorOr<PaymentConfirmationV1[]>> ListAsync(VerifiedBillingDelegation proof, Guid account, Guid order, Guid? after, CancellationToken ct) =>
        access.ExecuteAsync<PaymentConfirmationV1[]>(proof, async (_, token) =>
            await orders.MayAccessOrderAsync(account, order, proof.ActorId, token)
                ? await ListAsync(account, order, after, token) : BillingDelegationErrors.Denied, ct);
    public Task<ErrorOr<PaymentConfirmationDocument>> DocumentAsync(VerifiedBillingDelegation proof, Guid account, Guid order, Guid id, CancellationToken ct) =>
        access.ExecuteAsync<PaymentConfirmationDocument>(proof, async (_, token) =>
            await orders.MayAccessOrderAsync(account, order, proof.ActorId, token)
                ? await DocumentAsync(account, order, id, token) : BillingDelegationErrors.Denied, ct);
    public Task<ErrorOr<PaymentConfirmationV1[]>> ListAsync(AdminSessionCaller caller, Guid account, Guid order, Guid? after, CancellationToken ct) =>
        admins.InManualScopeAsync<PaymentConfirmationV1[]>(caller, account, order, false, false,
            (_, token) => ListAsync(account, order, after, token), ct);
    public Task<ErrorOr<PaymentConfirmationDocument>> DocumentAsync(AdminSessionCaller caller, Guid account, Guid order, Guid id, CancellationToken ct) =>
        admins.InManualScopeAsync<PaymentConfirmationDocument>(caller, account, order, false, false,
            (_, token) => DocumentAsync(account, order, id, token), ct);

    private async Task<ErrorOr<PaymentConfirmationV1[]>> ListAsync(Guid account, Guid order, Guid? after, CancellationToken ct) =>
        await orders.FindAsync(account, order, false, ct) is null ? Missing :
            await confirmations.ListConfirmationsAsync(account, order, after, ct);
    private async Task<ErrorOr<PaymentConfirmationDocument>> DocumentAsync(Guid account, Guid order, Guid id, CancellationToken ct) =>
        await confirmations.FindConfirmationAsync(account, order, id, ct) is { } snapshot
            ? new PaymentConfirmationDocument(PaymentConfirmationBuilder.Render(snapshot), snapshot.Receipt.Reference) : Missing;
    private static Error Missing => Error.NotFound(PaymentConfirmationsV1.NotFound, "The payment confirmation was not found.");
}
