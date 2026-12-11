using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
/// <summary>
/// Returns end to end: what the API posts as each return's accounting snapshot, and that Tally,
/// XLSX and the P&amp;L report the same adjustments in the period each was posted.
/// </summary>
[Collection("Integration Tests")]
public sealed partial class ReturnAccountingExportTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
#pragma warning restore CA1506
{
    private static readonly DateOnly June1 = new(2026, 6, 1);
    private static readonly DateOnly June30 = new(2026, 6, 30);
    private static readonly DateOnly July1 = new(2026, 7, 1);
    private static readonly DateOnly July31 = new(2026, 7, 31);

    private readonly ApiWebApplicationFactory _factory = new(fixture);

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task PartialRefund_UsesApprovedAdjustment()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop);

        var returnId = await RecordReturnAsync(shop, sale, ReturnPayoutDestination.Refund, Line(sale.LineId, 59m, "Opened pack"));

        var stored = await LoadReturnAsync(returnId);
        Assert.Equal(ReturnAccountingStatus.Balanced, stored.AccountingStatus);
        Assert.Equal("proportional-line-tax/1", stored.AccountingPolicyVersion);
        Assert.Equal(118m, stored.OriginalReturnedGross);
        Assert.Equal((50m, 9m, 0m), Split(stored));
        var leg = Assert.Single(stored.Settlements);
        Assert.Equal((ReturnSettlementKind.ExternalRefund, 59m), (leg.Kind, leg.Amount));

        var voucher = Assert.Single(await TallyVouchersAsync(shop, Today, Today), v => v.Type == "Credit Note");
        Assert.Equal(stored.CreditNoteDocument?.Number ?? stored.ReturnNumber, voucher.Number);
        Assert.Equal(sale.InvoiceNumber, voucher.Reference);
        Assert.Equal(
            [("Customer Refunds Clearing", 59m, false), ("Sales", 50m, true), ("Output CGST 9%", 4.5m, true), (
                "Output SGST 9%",
                4.5m,
                true)],
            voucher.Lines.ToArray());
    }

    [Fact]
    public async Task MixedDueAndStoreCredit_PreservesBothLegs()
    {
        using var shop = await OpenShopAsync();
        var customerId = await AddCustomerAsync(shop);
        var sale = await SellGoodsAsync(shop, customerId, paid: 18m);

        var returnId = await RecordReturnAsync(shop, sale, ReturnPayoutDestination.CreditNote, Line(sale.LineId));

        var stored = await LoadReturnAsync(returnId);
        var (creditNoteId, ledgerEntryId) = await QueryAsync(async db => (
            await db.CreditNotes.Where(n => n.SaleReturnId == returnId).Select(n => n.Id).SingleAsync(),
            await db.CustomerLedgerEntries
                .Where(e => e.SaleId == sale.SaleId && e.EntryType == CustomerLedgerEntryType.ReturnCredit)
                .Select(e => e.Id)
                .SingleAsync()));
        Assert.Equal(ReturnAccountingStatus.Balanced, stored.AccountingStatus);
        Assert.Collection(
            stored.Settlements.OrderBy(s => s.Sequence),
            receivable =>
            {
                Assert.Equal((ReturnSettlementKind.ReceivableReduction, 100m), (receivable.Kind, receivable.Amount));
                Assert.Equal(customerId, receivable.CustomerId);
                Assert.Equal(ledgerEntryId, receivable.CustomerLedgerEntryId);
            },
            storeCredit =>
            {
                Assert.Equal((ReturnSettlementKind.StoreCreditIssued, 18m), (storeCredit.Kind, storeCredit.Amount));
                Assert.Equal(creditNoteId, storeCredit.CreditNoteId);
            });

        var voucher = Assert.Single(await TallyVouchersAsync(shop, Today, Today), v => v.Type == "Credit Note");
        var customerLedger = $"Due Customer ({customerId.ToString("N")[..4].ToUpperInvariant()})";
        Assert.Contains((customerLedger, 100m, false), voucher.Lines);
        Assert.Contains(("Credit Note Liability", 18m, false), voucher.Lines);
    }

    [Fact]
    public async Task ZeroRefund_HasNoFinancialVoucherButPreservesStockFact()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop);
        var stockBefore = await BatchQuantityAsync(sale.BatchId);

        var returnId = await RecordReturnAsync(shop, sale, destination: null, Line(sale.LineId, 0m, "Goodwill exchange, no refund"));

        var stored = await LoadReturnAsync(returnId);
        Assert.Equal(ReturnAccountingStatus.Balanced, stored.AccountingStatus);
        Assert.Equal((0m, 0m, 0m), Split(stored));
        Assert.Empty(stored.Settlements);
        Assert.Equal(stockBefore + 1m, await BatchQuantityAsync(sale.BatchId));

        var vouchers = await TallyVouchersAsync(shop, Today, Today);
        Assert.DoesNotContain(vouchers, v => v.Number.StartsWith(stored.ReturnNumber, StringComparison.Ordinal));
        Assert.DoesNotContain(vouchers, v => v.RemoteId == returnId.ToString("D"));
        Assert.Single(vouchers, v => v.Type == "Sales");

        var adjustments = await XlsxAdjustmentRowsAsync(shop, Today, Today);
        var row = Assert.Single(adjustments);
        Assert.Equal(stored.ReturnNumber, row.ReturnNumber);
        Assert.Equal(118m, row.OriginalReturnedValue);
        Assert.Equal(0m, row.FinancialAdjustment);
    }

    [Fact]
    public async Task RepeatedFractionalReturns_AllocateFinalPaiseResidual()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 3m, salesPrice: 10.01m);
        Assert.Equal((35.44m, 5.41m), await QueryAsync(async db =>
        {
            var stored = await db.Sales.AsNoTracking().SingleAsync(s => s.Id == sale.SaleId);
            return (stored.TotalAmount, stored.TotalTaxAmount);
        }));

        var returns = new List<SaleReturn>();
        for (var i = 0; i < 3; i++)
        {
            returns.Add(
                await LoadReturnAsync(
                    await RecordReturnAsync(shop, sale, ReturnPayoutDestination.Refund, Line(sale.LineId, quantity: 1m))));
        }

        Assert.All(returns, r => Assert.Equal(ReturnAccountingStatus.Balanced, r.AccountingStatus));
        Assert.Equal([11.81m, 11.82m, 11.81m], returns.Select(r => r.TotalRefundAmount).ToArray());
        Assert.Equal([1.80m, 1.81m, 1.80m], returns.Select(r => r.AdjustmentTaxAmount!.Value).ToArray());
        Assert.Equal(35.44m, returns.Sum(r => r.TotalRefundAmount));
        Assert.Equal(5.41m, returns.Sum(r => r.AdjustmentTaxAmount!.Value));
        Assert.Equal(30.03m, returns.Sum(r => r.AdjustmentTaxableAmount!.Value));

        var creditNotes = (await TallyVouchersAsync(shop, Today, Today)).Where(v => v.Type == "Credit Note").ToList();
        Assert.Equal(3, creditNotes.Count);
        // The sale was issued with a document, so its returns reverse into the CGST and SGST halves.
        Assert.Equal(
            5.41m,
            creditNotes.SelectMany(v => v.Lines).Where(l => l.Ledger is "Output CGST 9%" or "Output SGST 9%").Sum(l => l.Amount));
    }

    [Fact]
    public async Task Void_ProducesLinkedReversalInItsOwnPeriod()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop);
        var returnId = await RecordReturnAsync(shop, sale, ReturnPayoutDestination.Refund, Line(sale.LineId));
        using (var voided = await SendAsync(shop, HttpMethod.Post, $"/api/sales/returns/{returnId}/void", new { reason = "Wrong invoice" }))
        {
            Assert.Equal(HttpStatusCode.NoContent, voided.StatusCode);
        }

        // Sold and returned in June, voided in July.
        await ExecuteAsync(db => db.Database.ExecuteSqlAsync(
            $"""
            UPDATE sales SET sold_at = {new DateTimeOffset(2026, 6, 10, 9, 0, 0, TimeSpan.Zero)}, business_date =
            {new DateOnly(2026, 6, 10)} WHERE id = {sale.SaleId}
            """));
        await ExecuteAsync(db => db.Database.ExecuteSqlAsync(
            $"""
            UPDATE sale_returns SET processed_at = {new DateTimeOffset(2026, 6, 12, 9, 0, 0, TimeSpan.Zero)}, voided_at
            = {new DateTimeOffset(2026, 7, 2, 9, 0, 0, TimeSpan.Zero)}, business_date = {new DateOnly(2026, 6, 12)},
            voided_business_date = {new DateOnly(2026, 7, 2)} WHERE id = {returnId}
            """));
        var stored = await LoadReturnAsync(returnId);
        var statutoryNote = stored.CreditNoteDocument;
        var returnNumber = statutoryNote?.Number ?? stored.ReturnNumber;
        var originalDate = statutoryNote?.Original.BusinessDate ?? new DateOnly(2026, 6, 10);
        var noteDate = statutoryNote?.BusinessDate ?? new DateOnly(2026, 6, 12);

        var june = await TallyVouchersAsync(shop, June1, June30);
        var creditNote = Assert.Single(june, v => v.Type == "Credit Note");
        Assert.Equal(returnNumber, creditNote.Number);
        Assert.Equal("20260612", creditNote.Date);
        Assert.Equal((sale.InvoiceNumber, originalDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)),
            (creditNote.Reference, creditNote.ReferenceDate));
        Assert.DoesNotContain(june, v => v.Type == "Journal");

        var july = await TallyVouchersAsync(shop, July1, July31);
        var reversal = Assert.Single(july);
        Assert.Equal(("Journal", $"{returnNumber}-VOID", "20260702"), (reversal.Type, reversal.Number, reversal.Date));
        Assert.Equal((returnNumber, noteDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)),
            (reversal.Reference, reversal.ReferenceDate));
        Assert.Equal(
            creditNote.Lines.Select(l => (l.Ledger, l.Amount, !l.IsDebit)).OrderBy(l => l.Ledger),
            reversal.Lines.OrderBy(l => l.Ledger));

        var julyReport = await ProfitLossAsync(shop, July1, July31);
        var reversalRow = Assert.Single(julyReport.GetProperty("items").EnumerateArray());
        Assert.True(reversalRow.GetProperty("isReversal").GetBoolean());
        Assert.Equal(118m, reversalRow.GetProperty("revenueAfterTax").GetDecimal());
        Assert.Equal(0, julyReport.GetProperty("summary").GetProperty("returnCount").GetInt32());

        var juneRows = await XlsxAdjustmentRowsAsync(shop, June1, June30);
        Assert.Equal([("Return", 118m)], juneRows.Select(r => (r.Entry, r.FinancialAdjustment)).ToArray());
        var julyRows = await XlsxAdjustmentRowsAsync(shop, July1, July31);
        Assert.Equal([("Void reversal", -118m)], julyRows.Select(r => (r.Entry, r.FinancialAdjustment)).ToArray());
    }

    [Fact]
    public async Task AllFormats_AgreeOnAdjustmentTotals()
    {
        using var shop = await OpenShopAsync();
        var customerId = await AddCustomerAsync(shop);
        var cashSale = await SellGoodsAsync(shop);
        var creditSale = await SellGoodsAsync(shop, customerId, paid: 18m);
        var partialSale = await SellGoodsAsync(shop);
        await RecordReturnAsync(shop, cashSale, ReturnPayoutDestination.Refund, Line(cashSale.LineId));
        await RecordReturnAsync(shop, creditSale, ReturnPayoutDestination.CreditNote, Line(creditSale.LineId));
        await RecordReturnAsync(shop, partialSale, ReturnPayoutDestination.Refund, Line(partialSale.LineId, 59m, "Opened pack"));

        var vouchers = await TallyVouchersAsync(shop, Today, Today);
        var tallyReturns = vouchers.Where(v => v.Type == "Credit Note")
            .Sum(decimal (TallyVoucher v) => v.Lines.Where(l => !l.IsDebit).Sum(l => l.Amount));
        Assert.All(vouchers, v => Assert.Equal(
            v.Lines.Where(l => l.IsDebit).Sum(l => l.Amount),
            v.Lines.Where(l => !l.IsDebit).Sum(l => l.Amount)));

        var xlsxReturns = (await XlsxAdjustmentRowsAsync(shop, Today, Today)).Sum(r => r.FinancialAdjustment);

        var report = await ProfitLossAsync(shop, Today, Today);
        var profitLossReturns = -report.GetProperty("summary").GetProperty("revenueIncludingTax").GetDecimal();

        Assert.Equal(295m, tallyReturns);
        Assert.Equal(295m, xlsxReturns);
        Assert.Equal(295m, profitLossReturns);

        using var pdf = await ExportAsync(shop, "pdf", Today, Today);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
    }

    // ── Arrange ─────────────────────────────────────────────────────────────────

    private static DateOnly Today => BusinessDates.Today;
}
