using System.Numerics;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed partial class TallySupplementalVouchers
{
    private async Task<ErrorOr<Success>> ReadPaymentsAsync(SourceWindow window, ReadBudget budget, VoucherCollector vouchers)
    {
        var reversals = await budget.LoadAsync(db.PaymentReversals.Where(reversal => reversal.ShopId == window.ShopId
            && reversal.BusinessDate >= window.From && reversal.BusinessDate <= window.To));
        var reversedIds = reversals.Select(reversal => reversal.ReceiptId).ToArray();
        var receipts = await budget.LoadAsync(db.PaymentReceipts.Where(receipt => receipt.ShopId == window.ShopId
            && ((receipt.BusinessDate >= window.From && receipt.BusinessDate <= window.To) || reversedIds.Contains(receipt.Id))));
        if (budget.Exceeded)
        {
            return budget.LimitError;
        }

        if (receipts.Count == 0 && reversals.Count == 0)
        {
            return Result.Success;
        }

        var facts = await ReadPaymentFactsAsync(window.ShopId, receipts, budget);
        if (budget.Exceeded)
        {
            return budget.LimitError;
        }

        var reversalsByReceipt = reversals.ToLookup(reversal => reversal.ReceiptId);
        var receiptIds = receipts.Select(receipt => receipt.Id).ToHashSet();
        if (reversals.Any(reversal => !receiptIds.Contains(reversal.ReceiptId)))
        {
            return Errors.Export.VoucherInvalid("payment reversal", "the original payment was not found");
        }

        foreach (var receipt in receipts.OrderBy(receipt => receipt.Id))
        {
            var result = AddPaymentVouchers(receipt, reversalsByReceipt[receipt.Id], facts, window, vouchers);
            if (result.IsError)
            {
                return result.Errors;
            }
        }

        return Result.Success;
    }

    private async Task<PaymentFacts> ReadPaymentFactsAsync(Guid shopId, IReadOnlyList<PaymentReceipt> receipts, ReadBudget budget)
    {
        var ids = receipts.Select(receipt => receipt.Id).ToArray();
        var allocations = await budget.LoadAsync(db.PaymentAllocations.Where(allocation => allocation.ShopId == shopId
            && ids.Contains(allocation.ReceiptId)));
        var invoiceIds = TargetIds(allocations, PaymentAllocationTargetType.CustomerInvoice);
        var billIds = TargetIds(allocations, PaymentAllocationTargetType.SupplierBill);
        var invoices = await budget.LoadAsync(db.Sales.Where(sale => sale.ShopId == shopId && invoiceIds.Contains(sale.Id))
            .Select(sale => new { sale.Id, Number = sale.InvoiceNumber, PartyId = sale.CustomerId }), row => row.Id);
        var bills = await budget.LoadAsync(db.SupplierBills.Where(bill => bill.ShopId == shopId && billIds.Contains(bill.Id))
            .Select(bill => new { bill.Id, Number = bill.SupplierDocumentNumber, PartyId = bill.SupplierId }), row => row.Id);
        var customers = PartyIds(receipts, PaymentPartyType.Customer);
        var suppliers = PartyIds(receipts, PaymentPartyType.Supplier);
        var customerParties = await budget.LoadAsync(db.Customers.Where(party => party.ShopId == shopId && customers.Contains(party.Id))
            .Select(party => new { party.Id, party.Name, party.Gstin, party.StateCode, party.RegistrationType }), row => row.Id);
        var supplierParties = await budget.LoadAsync(db.Suppliers.Where(party => party.ShopId == shopId && suppliers.Contains(party.Id))
            .Select(party => new { party.Id, Name = party.LegalName ?? party.Name, party.Gstin, party.StateCode, party.RegistrationType }),
            row => row.Id);
        var banks = await ReadBanksAsync(shopId, receipts.Select(receipt => receipt.BankAccountId), budget);
        return new PaymentFacts(
            allocations.ToLookup(allocation => allocation.ReceiptId),
            invoices.ToDictionary(target => target.Id, target => new PaymentTarget(target.Number, target.PartyId)),
            bills.ToDictionary(target => target.Id, target => new PaymentTarget(target.Number, target.PartyId)),
            customerParties.ToDictionary(party => party.Id,
                party => new PaymentParty(party.Name, party.Gstin, party.StateCode, party.RegistrationType?.ToString())),
            supplierParties.ToDictionary(party => party.Id,
                party => new PaymentParty(party.Name, party.Gstin, party.StateCode, party.RegistrationType.ToString())),
            banks);
    }

    private static Guid[] PartyIds(IEnumerable<PaymentReceipt> receipts, PaymentPartyType type) =>
        receipts.Where(receipt => receipt.PartyType == type).Select(receipt => receipt.PartyId).Distinct().ToArray();

    private static Guid[] TargetIds(IEnumerable<PaymentAllocation> allocations, PaymentAllocationTargetType type) =>
        allocations.Where(allocation => allocation.TargetType == type).Select(allocation => allocation.TargetId).Distinct().ToArray();

    private static ErrorOr<Success> AddPaymentVouchers(
        PaymentReceipt receipt,
        IEnumerable<PaymentReversal> reversals,
        PaymentFacts facts,
        SourceWindow window,
        VoucherCollector vouchers)
    {
        var customer = receipt.PartyType == PaymentPartyType.Customer;
        var type = customer ? "Receipt" : "Payment";
        var number = Number(customer ? "RCPT" : "PAY", receipt.Id);
        var tender = TenderLedger(vouchers.Ledgers, receipt.Method, receipt.BankAccountId, facts.Banks, type, number);
        if (tender.IsError)
        {
            return tender.Errors;
        }

        var parties = customer ? facts.Customers : facts.Suppliers;
        if (!parties.TryGetValue(receipt.PartyId, out var source))
        {
            return Errors.Export.VoucherInvalid(number, "the payment party was not found");
        }

        var party = vouchers.Ledgers.Party(receipt.PartyType.ToString(), receipt.PartyId, source.Name,
            source.Gstin, source.StateCode, source.Registration);
        var allocations = AllocatePayment(receipt, facts, number);
        if (allocations.IsError)
        {
            return allocations.Errors;
        }

        var id = receipt.Id.ToString("D");
        if (window.Contains(receipt.BusinessDate))
        {
            vouchers.Rows.Add(Voucher((id, number, type, receipt.BusinessDate),
                PaymentLines(receipt.Amount, tender.Value, party, !customer, allocations.Value),
                receipt.Notes, receipt.ExternalReference, party: party));
        }

        foreach (var reversal in reversals)
        {
            var reversedBills = ReverseBills(number, receipt.Amount, reversal.Amount, allocations.Value);
            if (reversedBills.IsError)
            {
                return reversedBills.Errors;
            }

            vouchers.Rows.Add(Voucher((id + "-rev", number + "-REV", customer ? "Payment" : "Receipt", reversal.BusinessDate),
                PaymentLines(reversal.Amount, tender.Value, party, customer, reversedBills.Value),
                reversal.Reason, number, receipt.BusinessDate, party));
        }

        return Result.Success;
    }

    private static AccountingVoucherLine[] PaymentLines(
        decimal amount,
        string tender,
        string party,
        bool debitParty,
        IReadOnlyList<AccountingBillAllocation> bills) =>
        [new AccountingVoucherLine(party, amount, debitParty) { Bills = bills }, new(tender, amount, !debitParty)];

    private static ErrorOr<IReadOnlyList<AccountingBillAllocation>> AllocatePayment(
        PaymentReceipt receipt,
        PaymentFacts facts,
        string number)
    {
        var bills = new List<AccountingBillAllocation>();
        var totalAllocated = 0m;
        foreach (var allocation in facts.Allocations[receipt.Id].OrderBy(row => row.TargetType).ThenBy(row => row.TargetId))
        {
            if (!receipt.CanSettle(allocation.TargetType))
            {
                return Errors.Export.VoucherInvalid(number, "a payment allocation targets an incompatible document");
            }

            totalAllocated += allocation.Amount;
            if (allocation.TargetType == PaymentAllocationTargetType.SupplierReceipt)
            {
                continue;
            }

            var targets = allocation.TargetType == PaymentAllocationTargetType.CustomerInvoice ? facts.Invoices : facts.Bills;
            if (!targets.TryGetValue(allocation.TargetId, out var target) || target.PartyId != receipt.PartyId)
            {
                return Errors.Export.VoucherInvalid(number, "a payment allocation document was not found for this party");
            }

            bills.Add(new(target.Number, AccountingBillKind.AgainstReference) { Amount = allocation.Amount });
        }

        if (totalAllocated > receipt.Amount)
        {
            return Errors.Export.VoucherInvalid(number, "payment allocations exceed the amount recorded");
        }

        var remainder = receipt.Amount - bills.Sum(bill => bill.Amount ?? 0m);
        if (remainder > 0m)
        {
            bills.Add(new(number, AccountingBillKind.OnAccount) { Amount = remainder });
        }

        return bills;
    }

    internal static ErrorOr<IReadOnlyList<AccountingBillAllocation>> ReverseBills(
        string number,
        decimal originalAmount,
        decimal reversedAmount,
        IReadOnlyList<AccountingBillAllocation> originals)
    {
        if (reversedAmount == originalAmount)
        {
            return ErrorOrFactory.From(originals);
        }

        if (reversedAmount <= 0m || reversedAmount > originalAmount || decimal.Round(reversedAmount, 2) != reversedAmount)
        {
            return Errors.TallyExport.AllocationSplitImpossible(number);
        }

        var originalPaise = new BigInteger(originalAmount * 100m);
        var reversalPaise = new BigInteger(reversedAmount * 100m);
        var split = new List<AccountingBillAllocation>(originals.Count);
        foreach (var allocation in originals)
        {
            var part = new BigInteger((allocation.Amount ?? originalAmount) * 100m);
            var share = BigInteger.DivRem(part * reversalPaise, originalPaise, out var remainder);
            if (remainder != 0)
            {
                return Errors.TallyExport.AllocationSplitImpossible(number);
            }

            if (share > 0)
            {
                split.Add(allocation with { Amount = (decimal)share / 100m });
            }
        }

        return split;
    }

    private sealed record PaymentTarget(string Number, Guid? PartyId);
    private sealed record PaymentParty(string Name, string? Gstin, string? StateCode, string? Registration);
    private sealed record PaymentFacts(
        ILookup<Guid, PaymentAllocation> Allocations,
        IReadOnlyDictionary<Guid, PaymentTarget> Invoices,
        IReadOnlyDictionary<Guid, PaymentTarget> Bills,
        IReadOnlyDictionary<Guid, PaymentParty> Customers,
        IReadOnlyDictionary<Guid, PaymentParty> Suppliers,
        IReadOnlyDictionary<Guid, BankLedgerSource> Banks);
}
