using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class GstCreditNoteVoidTests(PostgreSqlTestFixture fixture) : BusinessPostingPeriodTestBase(fixture)
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task VoidReturnWithCreditNote_CancelsNoteAndAppendsPositiveCancellationRowsInOriginalPeriod()
#pragma warning restore CA1506
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        Clock.Set(Utc(2026, 6, 10, 9, 0));
        var invoiceNumber = await SellAsync(shop, stock);

        Clock.Set(Utc(2026, 6, 15, 10, 0));
        var saleReturnId = await ReturnAsync(shop, invoiceNumber);

        // Void in the next month while June is still open: cancellation row stays in June (202606).
        Clock.Set(Utc(2026, 7, 3, 10, 0));
        using var voidResponse = await SendAsync(shop, HttpMethod.Post, $"/api/sales/returns/{saleReturnId}/void", new
        {
            reason = "Duplicate return entry",
        });
        var voidContent = await voidResponse.Content.ReadAsStringAsync();
        Assert.True(voidResponse.StatusCode == HttpStatusCode.NoContent, voidContent);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync();
            await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);

            var persisted = await db.SaleReturns.AsNoTracking().SingleAsync(r => r.Id == saleReturnId);
            Assert.True(persisted.IsVoided);
            Assert.Equal(GstCreditNoteStatus.Cancelled, persisted.CreditNoteStatus);

            var lines = await db.GstOutwardLines.AsNoTracking()
                .Where(l => l.SaleReturnId == saleReturnId)
                .OrderBy(l => l.EntryKind)
                .ToListAsync();
            Assert.Equal(2, lines.Count);

            var original = lines[0];
            var cancellation = lines[1];
            Assert.Equal(GstLedgerEntryKind.Original, original.EntryKind);
            Assert.Equal(GstLedgerEntryKind.Cancellation, cancellation.EntryKind);
            Assert.Equal(original.Id, cancellation.ReversesLineId);
            Assert.Equal(202606, original.ReturnPeriod);
            Assert.Equal(202606, cancellation.ReturnPeriod);
            Assert.Equal(0m, lines.Sum(l => l.TaxableValue));
            Assert.Equal(0m, lines.Sum(l => l.Cgst));
            Assert.Equal(0m, lines.Sum(l => l.SgstUtgst));
            Assert.Equal(0m, lines.Sum(l => l.InvoiceValue));
            await tx.RollbackAsync();
        }

        using var noteDoc = await GetJsonAsync(shop, $"/api/sales/returns/{saleReturnId}/credit-note");
        var root = noteDoc.RootElement;
        Assert.Equal("Cancelled", root.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, root.GetProperty("voidedAt").ValueKind);
        Assert.Equal("Duplicate return entry", root.GetProperty("voidReason").GetString());
    }

    [Fact]
    public async Task VoidReturn_WhenOriginalCreditNoteMonthIsClosed_ReturnsOriginalPeriodClosed()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        Clock.Set(Utc(2026, 6, 10, 9, 0));
        var invoiceNumber = await SellAsync(shop, stock);

        Clock.Set(Utc(2026, 6, 15, 10, 0));
        var saleReturnId = await ReturnAsync(shop, invoiceNumber);

        // Move into July and close June.
        Clock.Set(Utc(2026, 7, 5, 10, 0));
        using var closeResponse = await SendAsync(shop, HttpMethod.Post, "/api/posting-periods/2026-06/close", new
        {
            operationKey = $"close-june-{Guid.NewGuid():N}",
            reason = "June books finalized",
        });
        var closeContent = await closeResponse.Content.ReadAsStringAsync();
        Assert.True(closeResponse.IsSuccessStatusCode, closeContent);

        using var voidResponse = await SendAsync(shop, HttpMethod.Post, $"/api/sales/returns/{saleReturnId}/void", new
        {
            reason = "Late void attempt",
        });
        Assert.Equal(HttpStatusCode.Conflict, voidResponse.StatusCode);
        var body = await voidResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("GstCreditNote.OriginalPeriodClosed", body.GetProperty("errors")[0].GetProperty("code").GetString());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);

        var persisted = await db.SaleReturns.AsNoTracking().SingleAsync(r => r.Id == saleReturnId);
        Assert.False(persisted.IsVoided);
        Assert.Equal(GstCreditNoteStatus.Issued, persisted.CreditNoteStatus);
        Assert.Single(await db.GstOutwardLines.AsNoTracking().Where(l => l.SaleReturnId == saleReturnId).ToListAsync());
        await tx.RollbackAsync();
    }
}
