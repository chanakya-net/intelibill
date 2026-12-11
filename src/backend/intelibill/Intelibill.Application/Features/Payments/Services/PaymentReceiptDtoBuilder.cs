using Intelibill.Application.Features.Payments.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Payments.Services;

/// <summary>Builds the full <see cref="PaymentReceiptDto"/> from committed (or just saved) rows.</summary>
public sealed class PaymentReceiptDtoBuilder(
    IPaymentReceiptRepository receiptRepository,
    IInvoiceBalanceReader balanceReader,
    ICustomerRepository customerRepository,
    ISupplierRepository supplierRepository,
    IUserRepository userRepository)
{
#pragma warning disable CA1062 // An explicit null guard on receipt would change exception behavior.
    public async Task<PaymentReceiptDto> BuildAsync(PaymentReceipt receipt, CancellationToken cancellationToken)
    {
        var ids = new[] { receipt.Id };
        var allocations = await receiptRepository.GetAllocationsAsync(receipt.ShopId, ids, cancellationToken);
        var reversal = (await receiptRepository.GetReversalsAsync(receipt.ShopId, ids, cancellationToken)).SingleOrDefault();

        var labels = await TargetLabelsAsync(receipt, allocations, cancellationToken);
        var partyName = receipt.PartyType == PaymentPartyType.Customer
            ? (await customerRepository.GetByShopAndIdAsync(receipt.ShopId, receipt.PartyId, cancellationToken))?.Name
            : (await supplierRepository.GetByIdAsync(
                receipt.PartyId,
                cancellationToken)) is { } supplier && supplier.ShopId == receipt.ShopId
                ? supplier.Name
                : null;

        var allocated = reversal is null ? allocations.Sum(a => a.Amount) : 0m;
        return new PaymentReceiptDto(
            receipt.Id,
            receipt.PartyType,
            receipt.PartyId,
            partyName,
            receipt.Amount,
            receipt.Method,
            receipt.BankAccountId,
            receipt.ExternalReference,
            receipt.BusinessDate,
            receipt.ReceivedAt,
            receipt.Notes,
            receipt.CreatedBy,
            await UserNameAsync(receipt.CreatedBy, cancellationToken),
            receipt.LedgerEntryId,
            receipt.ExpenseId,
            allocated,
            reversal is null ? receipt.Amount - allocated : 0m,
            allocations
                .Select(a => new PaymentAllocationDto(
                    a.Id,
                    a.TargetType,
                    a.TargetId,
                    labels.GetValueOrDefault((a.TargetType, a.TargetId)),
                    a.Amount,
                    a.CreatedAt,
                    a.CreatedBy))
                .ToList(),
            reversal is null
                ? null
                : new PaymentReversalDto(
                    reversal.Id,
                    reversal.Amount,
                    reversal.Reason,
                    reversal.BusinessDate,
                    reversal.CreatedAt,
                    reversal.ReversedBy,
                    await UserNameAsync(reversal.ReversedBy, cancellationToken),
                    reversal.LedgerEntryId, reversal.SettlementEvidence));
    }
#pragma warning restore CA1062

    private async Task<Dictionary<(PaymentAllocationTargetType, Guid), string>> TargetLabelsAsync(
        PaymentReceipt receipt,
        IReadOnlyList<PaymentAllocation> allocations,
        CancellationToken ct)
    {
        var labels = new Dictionary<(PaymentAllocationTargetType, Guid), string>();
        foreach (var group in allocations.GroupBy(a => a.TargetType))
        {
            var ids = group.Select(a => a.TargetId).Distinct().ToArray();
            var shop = receipt.ShopId;
            var party = receipt.PartyId;
            IEnumerable<(Guid Id, string Label)> docs = group.Key switch
            {
                PaymentAllocationTargetType.CustomerInvoice => (await balanceReader.GetForCustomerAsync(shop, party, ids, ct))
                    .Select(b => (b.SaleId, b.InvoiceNumber)),
                PaymentAllocationTargetType.SupplierReceipt => (await balanceReader.GetForSupplierAsync(shop, party, ids, ct))
                    .Select(b => (b.PurchaseReceiptValueId, $"{b.ItemName} · {b.BatchNumber}")),
                PaymentAllocationTargetType.SupplierBill => (await balanceReader.GetSupplierBillBalancesAsync(shop, party, ids, ct))
                    .Select(b => (b.SupplierBillId, b.SupplierDocumentNumber)),
                _ => [],
            };
            foreach (var doc in docs)
            {
                labels[(group.Key, doc.Id)] = doc.Label;
            }
        }

        return labels;
    }

    private async Task<string?> UserNameAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userRepository.GetByIdAsync(userId, cancellationToken);
        return user is null ? null : $"{user.FirstName} {user.LastName}".Trim();
    }
}
