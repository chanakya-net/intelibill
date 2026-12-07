using System.Net;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class GstCreditNoteSeriesTests(PostgreSqlTestFixture fixture) : BusinessPostingPeriodTestBase(fixture)
{
    [Fact]
    public async Task Return_SecondShopOnTheDefaultCreditNoteSeriesUnderOneGstin_NamesTheCreditNoteSeries()
    {
        var gstin = TestTaxProfile.NewGstin();
        using var first = await OpenShopAsync(gstin, invoiceSeriesCode: "A");
        using var second = await OpenShopAsync(gstin, invoiceSeriesCode: "B");
        Clock.Set(Utc(2026, 6, 10, 9, 0));
        var firstInvoice = await SellAsync(first, await StockAsync(first));
        var secondInvoice = await SellAsync(second, await StockAsync(second));

        Clock.Set(Utc(2026, 6, 15, 10, 0));
        await ReturnAsync(first, firstInvoice);
        using var refused = await PostReturnAsync(second, secondInvoice);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        using var body = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
        var code = body.RootElement.GetProperty("errors")[0].GetProperty("code").GetString();
        Assert.Equal("Invoice.CreditNoteSeriesRegisteredToAnotherShop", code);
    }

    private async Task<HttpResponseMessage> PostReturnAsync(Shop shop, string invoiceNumber)
    {
        var (saleId, lineId) = await QueryAsync(async db =>
        {
            var sale = await db.Sales.AsNoTracking().Include(s => s.Items).SingleAsync(s => s.InvoiceNumber == invoiceNumber);
            return (sale.Id, sale.Items.Single().Id);
        });
        return await SendAsync(shop, HttpMethod.Post, $"/api/sales/{saleId}/returns", new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            items = new[]
            {
                new
                {
                    saleItemId = lineId,
                    quantity = 1m,
                    lineType = (int)SaleLineType.Goods,
                    condition = (int)SaleReturnCondition.Restockable,
                },
            },
        });
    }
}
