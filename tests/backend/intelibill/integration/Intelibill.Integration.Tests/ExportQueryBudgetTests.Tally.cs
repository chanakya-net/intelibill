using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Services.Exports;
using Intelibill.Infrastructure.Services.Time;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

public sealed partial class ExportQueryBudgetTests
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task TallyPayments_ReversePriorPeriodReceiptAndKeepItsRecordedBillReferences()
#pragma warning restore CA1506
    {
        var seed = await SeedAsync(1);
        var receipt = await AddReversedCustomerReceiptAsync(seed);
        var commands = new Commands();
        await using var db = await RuntimeAsync(seed.Shop.Id, seed.User.Id, commands);
        await using var snapshot = await new ExportReadStore(db).OpenSnapshotAsync(CancellationToken.None);

        var result = await new TallySupplementalVouchers(db, new BusinessClock(TimeProvider.System)).ReadAsync(
            seed.Shop.Id, June.From, June.To, SoldAt, SupplementalLedgers(), 100, CancellationToken.None);

        Assert.False(result.IsError, result.IsError ? result.FirstError.Description : null);
        var voucher = Assert.Single(result.Value.Vouchers);
        Assert.Equal($"{receipt.Id:D}-rev", voucher.RemoteId);
        Assert.Equal("Payment", voucher.Type);
        Assert.Equal("UPI", Assert.Single(voucher.Lines, line => !line.IsDebit).Ledger);
        var bills = Assert.Single(voucher.Lines, line => line.IsDebit).Bills;
        Assert.Collection(bills,
            bill => Assert.Equal(new AccountingBillAllocation("INV-OLD", AccountingBillKind.AgainstReference, 40m), bill),
            bill =>
            {
                Assert.Equal(AccountingBillKind.OnAccount, bill.Kind);
                Assert.Equal(10m, bill.Amount);
            });
        Assert.Empty(db.ChangeTracker.Entries());
        var selects = commands.Sql.Where(sql => sql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.All(selects, sql => Assert.Contains("LIMIT", sql, StringComparison.OrdinalIgnoreCase));
        Assert.InRange(selects.Length, 1, 18);
    }

    [Fact]
    public async Task TallyPayments_ChargesNestedAllocationRowsToTheSourceLimit()
    {
        var seed = await SeedAsync(1);
        await AddReversedCustomerReceiptAsync(seed);
        await using var db = await RuntimeAsync(seed.Shop.Id, seed.User.Id);
        await using var snapshot = await new ExportReadStore(db).OpenSnapshotAsync(CancellationToken.None);

        var result = await new TallySupplementalVouchers(db, new BusinessClock(TimeProvider.System)).ReadAsync(
            seed.Shop.Id, June.From, June.To, SoldAt, SupplementalLedgers(), 3, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Export.ReadLimitExceeded", result.FirstError.Code);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task TallyPayments_BeyondOnePage_UsesAKeysetCursorWithoutSkippingOrRepeatingReceipts()
    {
        var seed = await SeedAsync(1);
        var original = await AddReversedCustomerReceiptAsync(seed);
        await using (var owner = Owner())
        {
            await owner.Database.ExecuteSqlAsync($"""
                WITH copies AS MATERIALIZED (
                    SELECT jsonb_populate_record(NULL::payment_receipts, to_jsonb(source)
                        || jsonb_build_object('id', gen_random_uuid(), 'ledger_entry_id', gen_random_uuid(),
                            'business_date', {June.From})) AS receipt
                    FROM payment_receipts source CROSS JOIN generate_series(1, {ExportReadLimits.PageSize})
                    WHERE source.id = {original.Id}
                )
                INSERT INTO payment_receipts SELECT (receipt).* FROM copies
                """);
        }

        var commands = new Commands();
        await using var db = await RuntimeAsync(seed.Shop.Id, seed.User.Id, commands);
        await using var snapshot = await new ExportReadStore(db).OpenSnapshotAsync(CancellationToken.None);
        var result = await new TallySupplementalVouchers(db, new BusinessClock(TimeProvider.System)).ReadAsync(
            seed.Shop.Id, June.From, June.To, SoldAt, SupplementalLedgers(), 2_000, CancellationToken.None);

        Assert.False(result.IsError, result.IsError ? result.FirstError.Description : null);
        Assert.Equal(ExportReadLimits.PageSize + 1, result.Value.Vouchers.Select(voucher => voucher.RemoteId).Distinct().Count());
        var receiptQueries = commands.Sql.Where(sql => sql.Contains("FROM payment_receipts AS", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, receiptQueries.Length);
        Assert.All(receiptQueries, sql => Assert.Contains("ORDER BY", sql, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(">", receiptQueries[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task TallyExpenseCorrection_NetsPriorTenderAgainstTheRecordedDelta()
    {
        var seed = await SeedAsync(1);
        var corrected = await AddExpenseCorrectionAsync(seed);
        await using var db = await RuntimeAsync(seed.Shop.Id, seed.User.Id);
        await using var snapshot = await new ExportReadStore(db).OpenSnapshotAsync(CancellationToken.None);

        var result = await new TallySupplementalVouchers(db, new BusinessClock(TimeProvider.System)).ReadAsync(
            seed.Shop.Id, June.From, June.To, SoldAt, SupplementalLedgers(), 100, CancellationToken.None);

        Assert.False(result.IsError, result.IsError ? result.FirstError.Description : null);
        var voucher = Assert.Single(result.Value.Vouchers);
        Assert.Equal(corrected.Id.ToString("D"), voucher.RemoteId);
        Assert.Equal(corrected.OriginalExpenseId?.ToString("D"), Assert.Single(result.Value.VoidedRemoteIds));
        Assert.Equal([new("Cash", 100m, false), new("Card", 20m, true), new("Rent", 80m, true)], voucher.Lines);
    }

    private async Task<Expense> AddExpenseCorrectionAsync(Seed seed)
    {
        await using var db = Owner();
        var category = ExpenseCategory.Create(seed.Shop.Id, "Rent", SoldAt);
        var cash = new TillSettlementEvidence(TillSettlementDisposition.MoneyPaid,
            new TenderLine(ReceiptTenderMethod.Cash, 100m, null, null, null, null), "Original tender");
        var original = Expense.Create(seed.Shop.Id, category.Id, 100m, "Landlord", null,
            June.From.AddDays(-1), seed.User.Id, ExpenseTreatment.Operating, cash);
        var card = new TillSettlementEvidence(TillSettlementDisposition.MoneyReceived,
            new TenderLine(ReceiptTenderMethod.Card, 20m, null, null, null, null), "Refund of overpayment");
        var corrected = Expense.CreateCorrection(seed.Shop.Id, category.Id, 80m, "Landlord", null,
            June.From, seed.User.Id, original.Id, ExpenseTreatment.Operating, settlementEvidence: card);
        var supplierSettlement = Expense.CreateFromSupplierPayment(
            seed.Shop.Id,
            category.Id,
            (200m, "Supplier", null, June.From),
            seed.User.Id,
            null);
        original.MarkVoided();
        db.AddRange(category, original, corrected, supplierSettlement);
        await db.SaveChangesAsync();
        return corrected;
    }

    private async Task<PaymentReceipt> AddReversedCustomerReceiptAsync(Seed seed)
    {
        await using var db = Owner();
        var customer = Customer.Create(seed.Shop.Id, "Export buyer", "9876543210", null);
        var soldAt = SoldAt.AddMonths(-1);
        var sale = TestSales.Create(seed.Shop.Id, "INV-OLD", customer.Id, customer.Name, null,
            PaymentMethod.Cash, soldAt, 0m, 50m, 50m, 0m, []);
        var receipt = PaymentReceipt.Record(seed.Shop.Id, PaymentPartyType.Customer, customer.Id, 50m, ReceiptTenderMethod.Upi,
            null, null, sale.BusinessDate, soldAt.AddMinutes(20), null, Guid.NewGuid(), null, seed.User.Id).Value;
        var allocation = PaymentAllocation.Create(receipt, sale.Id, 40m, seed.User.Id).Value;
        var reversal = PaymentReversal.Create(receipt, "Payment was cancelled", Guid.NewGuid(), June.From, seed.User.Id).Value;
        db.AddRange(customer, sale, receipt, allocation, reversal);
        await db.SaveChangesAsync();
        return receipt;
    }

    private static TallyLedgerResolver SupplementalLedgers() =>
        new(new TallyProfileDto("Test", "AccountsOnly", "CashLedger", "Single", "Main Location",
            new Dictionary<string, string>(), 0, []), []);
}
