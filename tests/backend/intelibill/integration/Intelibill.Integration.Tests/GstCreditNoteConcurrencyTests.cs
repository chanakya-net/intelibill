using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class GstCreditNoteConcurrencyTests(PostgreSqlTestFixture fixture) : BusinessPostingPeriodTestBase(fixture)
{
    [Fact]
    public async Task TwoConcurrentReturnsOnDifferentSales_NumberConsecutivelyWithNoGapOrDuplicate()
    {
        using var shop = await OpenShopAsync();
        var stock1 = await StockAsync(shop);
        var stock2 = await StockAsync(shop);
        Clock.Set(Utc(2026, 6, 10, 9, 0));
        var inv1 = await SellAsync(shop, stock1);
        var inv2 = await SellAsync(shop, stock2);

        Clock.Set(Utc(2026, 6, 15, 10, 0));
        var returnIds = await Task.WhenAll(
            ReturnAsync(shop, inv1),
            ReturnAsync(shop, inv2));

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId);

        var numbers = await db.SaleReturns.AsNoTracking()
            .Where(r => returnIds.Contains(r.Id))
            .Select(r => r.CreditNoteNumber)
            .OrderBy(n => n)
            .ToListAsync();

        Assert.Equal(["CN/2627/000001", "CN/2627/000002"], numbers);

        var seq = await db.InvoiceSequences.AsNoTracking()
            .SingleAsync(s => s.ShopId == shop.ShopId && s.SeriesCode == "CN" && s.FiscalYearStart == 2026);
        Assert.Equal(DocumentNature.CreditNote, seq.Nature);
        Assert.Equal(3, seq.NextNumber);

        var ledgerRows = await db.GstOutwardLines.AsNoTracking()
            .Where(l => l.SaleReturnId != null && returnIds.Contains(l.SaleReturnId.Value))
            .ToListAsync();
        Assert.Equal(2, ledgerRows.Count);
        Assert.All(ledgerRows, row =>
        {
            Assert.Equal(GstDocumentKind.CreditNote, row.DocKind);
            Assert.Equal(GstLedgerEntryKind.Original, row.EntryKind);
            Assert.Equal(-100m, row.TaxableValue);
        });
        await tx.RollbackAsync();
    }
}
