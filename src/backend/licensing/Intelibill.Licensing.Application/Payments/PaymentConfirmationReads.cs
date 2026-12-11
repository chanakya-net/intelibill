using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// An order's payment confirmations and one rendered confirmation document, read inside the caller's scope: shared by
/// the provider and the merchant-delegated reads. Writes nothing.
/// </summary>
public sealed class PaymentConfirmationReads(ICheckoutOrderStore orders, IPaymentConfirmationStore confirmations)
{
    internal async Task<ErrorOr<PaymentConfirmationV1[]>> ListAsync(Guid account, Guid order, Guid? after,
        CancellationToken ct) =>
        await orders.FindAsync(account, order, false, ct) is null ? Errors.Billing.PaymentConfirmationNotFound :
            await confirmations.ListConfirmationsAsync(account, order, after, ct);

    internal async Task<ErrorOr<PaymentConfirmationDocument>> DocumentAsync(Guid account, Guid order, Guid id,
        CancellationToken ct) =>
        await confirmations.FindConfirmationAsync(account, order, id, ct) is { } snapshot
            ? new PaymentConfirmationDocument(PaymentConfirmationBuilder.Render(snapshot), snapshot.Receipt.Reference)
            : Errors.Billing.PaymentConfirmationNotFound;
}
