using ErrorOr;
using FluentValidation;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// The accepted order a manual payment pays and its checked confirmation input: shared by the order view, the preview and
/// the confirmation. Reads the order and the receiving account; writes nothing.
/// </summary>
public sealed class ManualPaymentInputs(ICheckoutOrderStore orders, IManualPaymentEvidence evidence,
    IValidator<ConfirmManualPayment> validator, CheckoutClock clock)
{
    internal async Task<ErrorOr<(CheckoutQuoteV1 Quote, ManualReceivingAccount Receiving, string Digest)>> ValidateAsync(
        Guid account, Guid order, ConfirmManualPayment? command, CancellationToken ct)
    {
        if (command is null || !validator.Validate(command).IsValid || command.ReceivedAt > clock.Time.GetUtcNow())
        {
            return Errors.ManualPayment.Invalid;
        }

        if (await AcceptedOrderAsync(account, order, ct) is not { } quote)
        {
            return Errors.ManualPayment.OrderNotFound;
        }

        if (quote.Revision != command.ExpectedRevision || quote.SnapshotHash != command.SnapshotHash)
        {
            return Errors.Billing.CheckoutSourceChanged;
        }

        if (quote.AmountPaise != command.AmountPaise || quote.Currency != command.Currency)
        {
            return Errors.ManualPayment.Invalid;
        }

        if (evidence.Account is not { } receiving)
        {
            return Errors.ManualPayment.Unavailable;
        }

        if (evidence.ReferenceDigest(command) is not { } digest)
        {
            return Errors.ManualPayment.Invalid;
        }

        return (quote, receiving, digest);
    }

    internal async Task<CheckoutQuoteV1?> AcceptedOrderAsync(Guid account, Guid order, CancellationToken ct) =>
        (await orders.FindAsync(account, order, false, ct))?.Quote is { Acceptance: { } acceptance } quote &&
        CheckoutPaymentStatusReader.Startable(quote) && acceptance.AcceptedAt < quote.ExpiresAt ? quote : null;

    internal async Task<ManualPaymentOrder> OrderViewAsync(CheckoutQuoteV1 quote, Guid? after, CancellationToken ct)
    {
        var shops = await orders.PageAsync(quote.AccountId, quote.OrderId, after, ct);
        return new(quote.AccountId, quote.OrderId, quote.Revision, quote.SnapshotHash, quote.PlanName, quote.Period,
            quote.AmountPaise, quote.Currency, quote.Acceptance!.AcceptedAt, quote.ShopCount, shops.Items, shops.NextCursor);
    }
}
