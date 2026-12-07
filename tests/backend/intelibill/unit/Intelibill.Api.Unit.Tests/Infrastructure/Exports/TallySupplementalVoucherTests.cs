using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Services.Exports;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

public sealed class TallySupplementalVoucherTests
{
    [Theory]
    [InlineData(false, true, 118, 100, 18, 0)]
    [InlineData(false, false, 118, 118, 0, 0)]
    [InlineData(true, true, 100, 100, 18, 18)]
    [InlineData(true, false, 100, 118, 0, 18)]
    public void Purchase_UsesPostedTaxAndKeepsPayableAndRcmSeparate(
        bool reverseCharge, bool eligible, int payable, int inventory, int inputTax, int liability)
    {
        var bill = RecordBill(reverseCharge, eligible, payable);
        var voucher = Assert.IsType<AccountingVoucher>(TallySupplementalVouchers.BuildPurchaseVoucher(
            Ledgers(), bill, bill.Lines));

        Assert.False(new AccountingVoucherValidator().Validate(voucher).IsError);
        Assert.Equal(payable, voucher.Lines.Single(line => line.Bill is not null).Amount);
        Assert.Equal(inventory, voucher.Lines.Single(line => line.Ledger == "Purchase @18%").Amount);
        Assert.Equal(inputTax, voucher.Lines.Where(line => line.IsDebit && line.Ledger.StartsWith("Input", StringComparison.Ordinal))
            .Sum(line => line.Amount));
        Assert.Equal(liability, voucher.Lines.Where(line => !line.IsDebit && line.Ledger.Contains("RCM", StringComparison.Ordinal))
            .Sum(line => line.Amount));
    }

    [Fact]
    public void StoreCreditVoid_UsesClearingOnlyIfItWasAStandaloneEarlierEvent()
    {
        var voidAt = new DateTimeOffset(2026, 6, 1, 11, 0, 0, TimeSpan.Zero);
        var note = CreditNote.Issue(Guid.NewGuid(), Guid.NewGuid(), 100m, "Refund credit", "CN-001", voidAt.AddDays(3)).Value;
        Assert.False(note.Void("Cancelled by the shop", voidAt).IsError);

        Assert.Equal("Store Credit Void Clearing", TallySupplementalVouchers.StoreCreditReturnReversalLedger(
            Ledgers(), note, voidAt.AddDays(1)));
        Assert.Equal("Credit Note Liability", TallySupplementalVouchers.StoreCreditReturnReversalLedger(Ledgers(), note, voidAt));
    }

    [Fact]
    public void StoreCreditExpiredBeforeReturnVoid_UsesItsEarlierForfeiturePosting()
    {
        var voidAt = new DateTimeOffset(2026, 6, 1, 11, 0, 0, TimeSpan.Zero);
        var note = CreditNote.Issue(Guid.NewGuid(), Guid.NewGuid(), 100m, "Refund credit", "CN-001", voidAt.AddDays(-1)).Value;
        Assert.False(note.Void("Cancelled by the shop", voidAt).IsError);

        Assert.Equal("Store Credit Forfeited", TallySupplementalVouchers.StoreCreditReturnReversalLedger(Ledgers(), note, voidAt));
    }

    [Fact]
    public void PartialReversal_KeepsPaiseOnTheSameBillsAndOnAccount()
    {
        AccountingBillAllocation[] original =
        [
            new("INV-1", AccountingBillKind.AgainstReference) { Amount = 40m },
            new("INV-2", AccountingBillKind.AgainstReference) { Amount = 50m },
            new("RCPT", AccountingBillKind.OnAccount) { Amount = 10m },
        ];

        var result = TallySupplementalVouchers.ReverseBills("RCPT", 100m, 17.50m, original);

        Assert.False(result.IsError);
        Assert.Equal([7m, 8.75m, 1.75m], result.Value.Select(bill => bill.Amount));
        Assert.Equal(original.Select(bill => bill.Name), result.Value.Select(bill => bill.Name));
    }

    [Fact]
    public void PartialReversal_RefusesWhenNoExactBillwiseSplitInPaiseExists()
    {
        AccountingBillAllocation[] original =
        [
            new("INV-1", AccountingBillKind.AgainstReference) { Amount = 0.01m },
            new("RCPT", AccountingBillKind.OnAccount) { Amount = 0.01m },
        ];

        var result = TallySupplementalVouchers.ReverseBills("RCPT", 0.02m, 0.01m, original);

        Assert.True(result.IsError);
        Assert.Equal("TallyExport.AllocationSplitImpossible", result.FirstError.Code);
    }

    private static TallyLedgerResolver Ledgers() =>
        new(new TallyProfileDto("Test", "AccountsOnly", "CashLedger", "Single", "Main Location",
            new Dictionary<string, string>(), 0, []), []);

    private static SupplierBill RecordBill(bool reverseCharge, bool eligible, decimal payable)
    {
        const string gstin = "29ABCDE1234F1ZW";
        var date = new DateOnly(2026, 6, 1);
        var taxProfile = SupplierGstProfile.Create(
            reverseCharge ? SupplierRegistrationType.Unregistered : SupplierRegistrationType.Regular,
            reverseCharge ? null : gstin, "29", pan: null, legalName: "Supplier").Value;
        var supplier = Supplier.Create(Guid.NewGuid(), "Supplier", null, null, new(null, null, null), taxProfile, true, false);
        var input = new SupplierBillInput(SupplierBillDocumentType.Invoice, SupplierBillSource.Standalone, "INV-1", date, date,
            new GstReturnMonth(202606), TaxRegime.Regular, gstin, "29", null, reverseCharge, 0m, payable, null);
        var line = new SupplierBillLineInput(null, null, null, "Hardware", "8471", "NOS", 1m, GstSupplyClass.Taxable,
            100m, 18m, 0m, new GstInwardTaxAmounts(0m, 9m, 9m, 0m),
            eligible ? ItcEligibility.Eligible : ItcEligibility.IneligibleOther, ItcNature.Inputs);
        var recorded = SupplierBill.Record(supplier, input, [line], null, Guid.NewGuid(),
            new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero));
        Assert.False(recorded.IsError);
        return recorded.Value;
    }
}
