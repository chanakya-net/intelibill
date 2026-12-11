using GstStateCodes = Intelibill.Domain.Common.GstStateCodes;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed partial class TallySupplementalVouchers
{
    private async Task<ErrorOr<Success>> ReadPurchasesAsync(SourceWindow window, ReadBudget budget, VoucherCollector vouchers)
    {
        var bills = await budget.LoadAsync(db.SupplierBills.Where(bill => bill.ShopId == window.ShopId
            && ((bill.BookingDate >= window.From && bill.BookingDate <= window.To)
                || (bill.Status == SupplierBillStatus.Voided && bill.VoidedAt >= window.StartUtc && bill.VoidedAt < window.EndUtc))));
        if (budget.Exceeded)
        {
            return budget.LimitError;
        }

        foreach (var bill in bills.Where(bill => bill.Status == SupplierBillStatus.Voided))
        {
            vouchers.Voided.Add(bill.Id.ToString("D"));
        }

        var active = bills.Where(bill => bill.Status == SupplierBillStatus.Recorded).ToArray();
        if (active.Length > 0)
        {
            var ids = active.Select(bill => bill.Id).ToArray();
            var rows = await budget.LoadAsync(db.SupplierBillLines.Where(line => line.ShopId == window.ShopId
                && ids.Contains(line.SupplierBillId)));
            if (budget.Exceeded)
            {
                return budget.LimitError;
            }

            var linesByBill = rows.ToLookup(line => line.SupplierBillId);
            foreach (var bill in active.OrderBy(bill => bill.Id))
            {
                var voucher = BuildPurchaseVoucher(vouchers.Ledgers, bill, linesByBill[bill.Id]);
                if (voucher is not null)
                {
                    vouchers.Rows.Add(voucher);
                }
            }
        }

        return await ReadLegacyReturnCreditsAsync(window, budget, vouchers);
    }

    internal static AccountingVoucher? BuildPurchaseVoucher(
        TallyLedgerResolver ledgers,
        SupplierBill bill,
        IEnumerable<SupplierBillLine> rows)
    {
        var lines = new List<AccountingVoucherLine>();
        var debitPurchase = bill.DocumentType != SupplierBillDocumentType.CreditNote;
        foreach (var row in rows.OrderBy(line => line.LineNumber))
        {
            var amount = PurchaseBaseAmount(bill, row);
            if (amount > 0m)
            {
                lines.Add(new(PurchaseLedger(ledgers, row.RatePercent), amount, debitPurchase));
            }

            var components = TaxComponents(
                (row.RatePercent, row.CessRatePercent),
                row.Igst,
                row.Cgst,
                row.SgstUtgst,
                row.Cess,
                row.IsUtgst);
            AddInputTax(ledgers, lines, new InwardTaxPosting(components, row.ItcEligibility == ItcEligibility.Eligible,
                bill.ReverseCharge), debitPurchase);
        }

        if (bill.RoundOff != 0m)
        {
            var roundOff = ledgers.Ledger("RoundOff", "", "Round Off", "Indirect Expenses");
            lines.Add(new(roundOff, Math.Abs(bill.RoundOff), debitPurchase == (bill.RoundOff > 0m)));
        }

        // Zero-value GST evidence has no party balance. A zero-value bill can still carry RCM postings.
        if (bill.DocumentTotal == 0m)
        {
            return lines.Count == 0
                ? null
                : Voucher((bill.Id.ToString("D"), bill.SupplierDocumentNumber, "Journal", bill.BookingDate),
                    AggregatePostingLines(lines), bill.Notes, bill.SupplierDocumentNumber, bill.SupplierDocumentDate);
        }

        var party = ledgers.Party("Supplier", bill.SupplierId, bill.SupplierLegalName,
            bill.SupplierGstin, bill.SupplierStateCode, bill.SupplierRegistrationType.ToString());
        var allocation = bill.OriginalDocumentNumber is { } original
            ? new AccountingBillAllocation(original, AccountingBillKind.AgainstReference)
            : new AccountingBillAllocation(bill.SupplierDocumentNumber, AccountingBillKind.NewReference);
        var postings = AggregatePostingLines(lines);
        postings.Insert(0, new AccountingVoucherLine(party, bill.DocumentTotal, !debitPurchase) { Bill = allocation });
        return Voucher((bill.Id.ToString("D"), bill.SupplierDocumentNumber, debitPurchase ? "Purchase" : "Debit Note", bill.BookingDate),
            postings, bill.Notes, bill.SupplierDocumentNumber, bill.SupplierDocumentDate, party) with
        {
            Gst = new AccountingVoucherGst(
                bill.RecipientGstin,
                GstStateCodes.Find(bill.RecipientStateCode)?.Name,
                bill.SupplierLegalName,
                bill.SupplierGstin,
                GstStateCodes.Find(bill.SupplierStateCode)?.Name,
                GstStateCodes.Find(bill.PlaceOfSupplyStateCode)?.Name)
            {
                PartyRegistrationType = bill.SupplierRegistrationType.ToString(),
            },
        };
    }

    internal static decimal PurchaseBaseAmount(SupplierBill bill, SupplierBillLine row)
    {
        var tax = row.Igst + row.Cgst + row.SgstUtgst + row.Cess;
        if (bill.ReverseCharge)
        {
            return row.ItcEligibility == ItcEligibility.Eligible ? row.LineTotal : row.LineTotal + tax;
        }

        return row.LineTotal - row.ItcIgst - row.ItcCgst - row.ItcSgstUtgst - row.ItcCess;
    }

    internal static string PurchaseLedger(TallyLedgerResolver ledgers, decimal rate)
    {
        if (ledgers.Mapping("Purchase", TallyProfileRules.Rate(rate)) is null && ledgers.Mapping("Purchase", "") is { } mapping)
        {
            return ledgers.Ledger("Purchase", "", mapping.LedgerName, mapping.ParentGroup);
        }

        return ledgers.Purchase(rate, null);
    }

    private static List<AccountingVoucherLine> AggregatePostingLines(IEnumerable<AccountingVoucherLine> lines) => lines
        .GroupBy(line => (line.Ledger, line.IsDebit))
        .Select(group => new AccountingVoucherLine(group.Key.Ledger, group.Sum(line => line.Amount), group.Key.IsDebit))
        .ToList();

    private async Task<ErrorOr<Success>> ReadLegacyReturnCreditsAsync(SourceWindow window, ReadBudget budget, VoucherCollector vouchers)
    {
        var credits = await budget.LoadAsync(db.SupplierReturnCredits.Where(credit => credit.ShopId == window.ShopId
            && credit.BusinessDate >= window.From && credit.BusinessDate <= window.To));
        if (budget.Exceeded)
        {
            return budget.LimitError;
        }

        if (credits.Count == 0)
        {
            return Result.Success;
        }

        var creditIds = credits.Select(credit => credit.Id).ToArray();
        var recordedBills = from bill in db.SupplierBills
                            join line in db.SupplierBillLines on bill.Id equals line.SupplierBillId
                            where bill.ShopId == window.ShopId && line.ShopId == window.ShopId
                                && bill.Source == SupplierBillSource.SupplierReturnCredit
                            select new { bill.SupplierReturnId, line.ReceiptValueId };
        var creditedLots = from line in db.SupplierReturnCreditLines
                           join credit in db.SupplierReturnCredits on line.SupplierReturnCreditId equals credit.Id
                           where line.ShopId == window.ShopId && credit.ShopId == window.ShopId && creditIds.Contains(credit.Id)
                               && line.AcceptedAmount > 0m && !recordedBills.Any(posted =>
                                   posted.SupplierReturnId == credit.SupplierReturnId && posted.ReceiptValueId == line.ReceiptValueId)
                           select new { line.Id, line.SupplierReturnCreditId, line.AcceptedAmount };
        var lots = await budget.LoadAsync(creditedLots, line => line.Id);
        var amounts = lots.GroupBy(line => line.SupplierReturnCreditId)
            .ToDictionary(group => group.Key, group => group.Sum(line => line.AcceptedAmount));
        var returnIds = credits.Where(credit => amounts.ContainsKey(credit.Id)).Select(credit => credit.SupplierReturnId).ToArray();
        var returns = await budget.LoadAsync(from shipment in db.SupplierReturns
                                             join supplier in db.Suppliers on shipment.SupplierId equals supplier.Id
                                             where shipment.ShopId == window.ShopId
                                                 && supplier.ShopId == window.ShopId && returnIds.Contains(shipment.Id)
                                             select new
                                             {
                                                 ReturnId = shipment.Id,
                                                 shipment.ReturnNumber,
                                                 PartyId = supplier.Id,
                                                 Name = supplier.LegalName ?? supplier.Name,
                                                 supplier.Gstin,
                                                 supplier.StateCode,
                                                 Registration = supplier.RegistrationType,
                                             }, row => row.ReturnId);
        if (budget.Exceeded)
        {
            return budget.LimitError;
        }

        var sources = returns.ToDictionary(shipment => shipment.ReturnId, shipment => new AcceptedCreditParty(
            shipment.ReturnNumber, shipment.PartyId, shipment.Name, shipment.Gstin, shipment.StateCode, shipment.Registration));
        foreach (var credit in credits.Where(credit => amounts.ContainsKey(credit.Id)).OrderBy(credit => credit.Id))
        {
            if (!sources.TryGetValue(credit.SupplierReturnId, out var shipment))
            {
                return Errors.Export.VoucherInvalid(Number("DN", credit.Id), "the credited supplier was not found");
            }

            vouchers.Rows.Add(LegacyReturnCreditVoucher(credit, shipment, amounts[credit.Id], vouchers.Ledgers));
        }

        return Result.Success;
    }

    private static AccountingVoucher LegacyReturnCreditVoucher(
        SupplierReturnCredit credit,
        AcceptedCreditParty source,
        decimal amount,
        TallyLedgerResolver ledgers)
    {
        var party = ledgers.Party("Supplier", source.PartyId, source.Name, source.Gstin, source.StateCode,
            source.Registration.ToString());
        var number = Number("DN", credit.Id);
        var partyLine = new AccountingVoucherLine(party, amount, true)
        {
            Bill = new AccountingBillAllocation(number, AccountingBillKind.OnAccount),
        };
        return Voucher((credit.Id.ToString("D"), number, "Debit Note", credit.BusinessDate),
            [partyLine, new(PurchaseLedger(ledgers, 0m), amount, false)],
            credit.Reason, credit.SupplierReference ?? source.ReturnNumber, party: party);
    }

    private sealed record AcceptedCreditParty(
        string ReturnNumber,
        Guid PartyId,
        string Name,
        string? Gstin,
        string? StateCode,
        SupplierRegistrationType Registration);
}
