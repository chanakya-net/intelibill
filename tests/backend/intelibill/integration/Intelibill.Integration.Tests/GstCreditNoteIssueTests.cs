using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class GstCreditNoteIssueTests(PostgreSqlTestFixture fixture) : BusinessPostingPeriodTestBase(fixture)
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task ReturnOnRegularTaxInvoice_PersistsCreditNoteLedgerAndServesDocumentEndpoint()
#pragma warning restore CA1506
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        Clock.Set(Utc(2026, 6, 10, 9, 0));
        var invoiceNumber = await SellAsync(shop, stock);
        var saleId = await SaleIdAsync(invoiceNumber);

        Clock.Set(Utc(2026, 6, 15, 10, 0));
        var saleReturnId = await ReturnAsync(shop, invoiceNumber);

        // Verify persisted sale_returns, invoice_sequences, and negative gst_outward_lines.
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync();
            await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);

            var persisted = await db.SaleReturns.AsNoTracking().SingleAsync(r => r.Id == saleReturnId);
            Assert.Equal("CN/2627/000001", persisted.CreditNoteNumber);
            Assert.Equal(2026, persisted.CreditNoteFiscalYearStart);
            Assert.Equal(GstCreditNoteStatus.Issued, persisted.CreditNoteStatus);
            Assert.Equal(202606, persisted.CreditNoteReturnPeriod);
            Assert.NotNull(persisted.CreditNoteDocument);
            Assert.Equal(118m, persisted.CreditNoteDocument!.Totals.NoteValue);

            var seq = await db.InvoiceSequences.AsNoTracking()
                .SingleAsync(s => s.ShopId == shop.ShopId && s.SeriesCode == "CN" && s.FiscalYearStart == 2026);
            Assert.Equal(DocumentNature.CreditNote, seq.Nature);
            Assert.Equal(2, seq.NextNumber);

            var ledgerLine = await db.GstOutwardLines.AsNoTracking()
                .SingleAsync(l => l.SaleReturnId == saleReturnId);
            Assert.Equal(GstDocumentKind.CreditNote, ledgerLine.DocKind);
            Assert.Equal(GstLedgerEntryKind.Original, ledgerLine.EntryKind);
            Assert.Null(ledgerLine.ReversesLineId);
            Assert.Equal(202606, ledgerLine.ReturnPeriod);
            Assert.Equal(-100m, ledgerLine.TaxableValue);
            Assert.Equal(-9m, ledgerLine.Cgst);
            Assert.Equal(-9m, ledgerLine.SgstUtgst);
            Assert.Equal(0m, ledgerLine.Igst);
            Assert.Equal(-118m, ledgerLine.InvoiceValue);
            Assert.Equal(invoiceNumber, ledgerLine.OriginalDocNumber);
            await tx.RollbackAsync();
        }

        // Verify GET /api/sales/{saleId} carries gstCreditNote summary.
        using (var saleDoc = await GetJsonAsync(shop, $"/api/sales/{saleId}"))
        {
            var ret = saleDoc.RootElement.GetProperty("returns").EnumerateArray().Single();
            var summary = ret.GetProperty("gstCreditNote");
            Assert.Equal("CN/2627/000001", summary.GetProperty("number").GetString());
            Assert.Equal("2026-06-15", summary.GetProperty("businessDate").GetString());
            Assert.Equal("Issued", summary.GetProperty("status").GetString());
            Assert.Equal(118m, summary.GetProperty("noteValue").GetDecimal());
        }

        // Verify GET /api/sales/returns/{saleReturnId}/credit-note returns full frozen snapshot.
        using (var noteDoc = await GetJsonAsync(shop, $"/api/sales/returns/{saleReturnId}/credit-note"))
        {
            var root = noteDoc.RootElement;
            Assert.Equal(saleReturnId, root.GetProperty("saleReturnId").GetGuid());
            Assert.Equal("Issued", root.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("voidedAt").ValueKind);
            var document = root.GetProperty("document");
            Assert.Equal("CN/2627/000001", document.GetProperty("number").GetString());
            Assert.Equal("CreditNote", document.GetProperty("nature").GetString());
            Assert.Equal(invoiceNumber, document.GetProperty("original").GetProperty("number").GetString());
            Assert.Equal(118m, document.GetProperty("totals").GetProperty("noteValue").GetDecimal());
        }
    }

    [Fact]
    public async Task FailedReturn_PastDeadlineOrValidationFailure_LeavesCreditNoteSequenceUntouched()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        Clock.Set(Utc(2026, 3, 20, 9, 0)); // FY 2025-26 -> statutory deadline is 2026-11-30
        var invoiceNumber = await SellAsync(shop, stock);
        var saleId = await SaleIdAsync(invoiceNumber);
        var saleItemId = await SaleLineIdAsync(invoiceNumber);

        // Attempt return after 30 Nov 2026: refused with GstCreditNote.TimeLimitExpired.
        Clock.Set(Utc(2026, 12, 1, 10, 0));
        using var lateResponse = await SendAsync(shop, HttpMethod.Post, $"/api/sales/{saleId}/returns", new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            items = new[]
            {
                new
                {
                    saleItemId,
                    quantity = 1m,
                    lineType = (int)SaleLineType.Goods,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = 118m,
                },
            },
        });
        Assert.Equal(HttpStatusCode.Conflict, lateResponse.StatusCode);
        var lateBody = await lateResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("GstCreditNote.TimeLimitExpired", lateBody.GetProperty("errors")[0].GetProperty("code").GetString());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);
        Assert.False(await db.InvoiceSequences.AnyAsync(s => s.ShopId == shop.ShopId && s.SeriesCode == "CN"));
        Assert.Empty(await db.SaleReturns.Where(r => r.SaleId == saleId).ToListAsync());
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task InvoiceNumberAllocator_WhenReusingInvoiceSeriesForCreditNote_ReturnsSeriesNatureConflict()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        Clock.Set(Utc(2026, 6, 10, 9, 0));
        await SellAsync(shop, stock); // opens series "A" with DocumentNature.Invoice

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);

        var shopEntity = await db.Shops.SingleAsync(s => s.Id == shop.ShopId);
        var allocator = scope.ServiceProvider.GetRequiredService<IInvoiceNumberAllocator>();
        var conflict = await allocator.AllocateAsync(
            new InvoiceSeriesKey(
                shopEntity.Id,
                shopEntity.SellerRegistrationKey,
                shopEntity.InvoiceSeriesCode,
                new FiscalYear(2026),
                DocumentNature.CreditNote),
            CancellationToken.None);

        Assert.True(conflict.IsError);
        Assert.Equal("Invoice.SeriesNatureConflict", conflict.FirstError.Code);
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task TaxProfile_UpdatesCreditNoteSeriesCode_AndRefusesEqualSeriesCodes()
    {
        using var shop = await OpenShopAsync();
        string gstin;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            gstin = (await db.Shops.AsNoTracking().SingleAsync(s => s.Id == shop.ShopId)).GstNumber!;
        }

        using var conflict = await SendAsync(shop, HttpMethod.Put, $"/api/shops/{shop.ShopId}/tax-profile", new
        {
            legalName = "Test Legal Pvt Ltd",
            stateCode = "29",
            taxRegime = (int)TaxRegime.Regular,
            gstNumber = gstin,
            invoiceSeriesCode = "INV",
            creditNoteSeriesCode = "INV",
            eInvoiceStatus = (int)EInvoiceStatus.BelowThreshold,
        });
        Assert.Equal(HttpStatusCode.BadRequest, conflict.StatusCode);
        var conflictBody = await conflict.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("TaxProfile.SeriesCodesMustDiffer", conflictBody.GetProperty("errors")[0].GetProperty("code").GetString());

        using var ok = await SendAsync(shop, HttpMethod.Put, $"/api/shops/{shop.ShopId}/tax-profile", new
        {
            legalName = "Test Legal Pvt Ltd",
            stateCode = "29",
            taxRegime = (int)TaxRegime.Regular,
            gstNumber = gstin,
            invoiceSeriesCode = "INV",
            creditNoteSeriesCode = "CRN",
            eInvoiceStatus = (int)EInvoiceStatus.BelowThreshold,
        });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var okBody = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("CRN", okBody.GetProperty("taxProfile").GetProperty("creditNoteSeriesCode").GetString());

        using var details = await GetJsonAsync(shop, $"/api/shops/{shop.ShopId}");
        Assert.Equal("CRN", details.RootElement.GetProperty("taxProfile").GetProperty("creditNoteSeriesCode").GetString());
    }
}
