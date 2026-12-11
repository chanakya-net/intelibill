using System.Net;
using System.Net.Http.Json;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

public sealed partial class SalePostingGateLicensingTests
{
    [Theory]
    [InlineData(false, false, false, null)]
    [InlineData(false, true, true, "9999")]
    [InlineData(false, false, true, null)]
    [InlineData(true, false, false, null)]
    [InlineData(true, true, false, "999999")]
    [InlineData(true, false, false, "998311", 80)]
    public async Task Unregistered_online_sale_uses_final_price_and_issues_one_receipt(
        bool service, bool included, bool discounted, string? hsn, int sentPrice = 100)
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var binding = await OpenTradingAsync(client);
        var saved = service
            ? await SeedServiceAsync(client, 100m, 18m, included)
            : await SeedGoodsAsync(client, 100m, 18m, included);
        var line = saved with { HsnCode = hsn, TaxRatePercent = hsn is null ? 18m : 0m, SalesPrice = sentPrice };
        var saleDiscount = new { type = discounted ? "Flat" : "None", value = discounted ? 10m : 0m };
        var expected = discounted ? 90m : 100m;
        var request = SaleRequest(line);
        await AssertZeroGstPreviewAsync(
            client, new { items = new[] { PreviewLine(line) }, saleDiscount }, expected, sentPrice);

        object Post(decimal paidAmount) => new
        {
            request.IdempotencyKey,
            request.PaymentMethod,
            request.DueAmount,
            request.Items,
            paidAmount,
            saleDiscount,
        };

        using var wrongTender = await client.PostAsJsonAsync("/api/sales", Post(expected - 1m), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, wrongTender.StatusCode);
        await AssertNoPostingAsync(binding.Shop, service ? null : line.InventoryBatchId);

        var posted = await PostSaleAsync(client, Post(expected));
        Assert.Equal(expected, posted.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(0m, posted.GetProperty("totalTaxAmount").GetDecimal());
        var document = posted.GetProperty("document");
        Assert.Equal("Receipt", document.GetProperty("documentType").GetString());
        Assert.EndsWith("/000001", document.GetProperty("number").GetString());
        Assert.Contains(document.GetProperty("declarations").EnumerateArray(), d => d.GetString() == "NotRegisteredUnderGst");
        var documentLine = document.GetProperty("lines")[0];
        Assert.Null(documentLine.GetProperty("hsnOrSac").GetString());
        Assert.Equal("Taxable", documentLine.GetProperty("supplyClass").GetString());
        AssertReplay(posted, await PostSaleAsync(client, Post(expected)));

        using var history = await client.GetAsync($"/api/sales/{posted.GetProperty("saleId").GetGuid()}", Ct);
        Assert.Equal(document.GetRawText(), (await ReadSuccessAsync(history)).GetProperty("document").GetRawText());

        await using var db = Open(Migrator);
        Assert.Equal(2, await db.InvoiceSequences.Where(x => x.ShopId == binding.Shop).Select(x => x.NextNumber).SingleAsync(Ct));
        Assert.Equal(service ? 0 : 1, await db.StockTransactions.CountAsync(
            x => x.ShopId == binding.Shop && x.TransactionType == StockTransactionType.Out, Ct));
        if (!service)
        {
            Assert.Equal(9m, await db.InventoryBatches.Where(x => x.Id == line.InventoryBatchId).Select(x => x.Quantity).SingleAsync(Ct));
        }
    }

    [Fact]
    public async Task Unregistered_online_sale_replays_without_a_second_cash_movement()
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var binding = await OpenTradingAsync(client);
        var goods = await SeedGoodsAsync(client, 100m, 18m);
        var options = host.Services.GetRequiredService<IOptions<TillSessionOptions>>().Value;
        options.Enabled = true;
        options.AllowedShopIds = [binding.Shop];
        await TillTestContext.OptInAsync(Migrator, binding.Shop);
        await using var tills = new TillTestContext(Migrator, binding.Shop, new TillTestClock { Now = _clock.Now });
        var actor = await tills.Db.ShopMemberships.Where(x => x.ShopId == binding.Shop).Select(x => x.UserId).SingleAsync(Ct);
        var till = await tills.CreateAsync(binding.Shop, actor);
        var session = await tills.OpenAsync(binding.Shop, actor, till.Id);
        var sale = SaleRequest(goods);
        var request = new
        {
            sale.IdempotencyKey,
            sale.PaymentMethod,
            sale.PaidAmount,
            sale.DueAmount,
            sale.Items,
            till = new { sessionId = session.Id },
            tenderLines = new[] { new { method = "Cash", appliedAmount = 100m } },
        };

        var posted = await PostSaleAsync(client, request);
        AssertReplay(posted, await PostSaleAsync(client, request));

        await using var db = Open(Migrator);
        var movement = await db.TillMovements.SingleAsync(x => x.ShopId == binding.Shop, Ct);
        Assert.Equal(100m, movement.SignedAmount);
        Assert.Equal(session.Id, movement.SessionId);
        Assert.Single(await db.StockTransactions.Where(
            x => x.ShopId == binding.Shop && x.TransactionType == StockTransactionType.Out).ToListAsync(Ct));
        Assert.Equal(2, await db.InvoiceSequences.Where(x => x.ShopId == binding.Shop).Select(x => x.NextNumber).SingleAsync(Ct));
    }

    [Theory]
    [InlineData("Regular", 18, 118, "TaxInvoice")]
    [InlineData("Composition", 0, 100, "BillOfSupply")]
    public async Task Registered_online_sale_keeps_its_pricing_hsn_and_document_rules(
        string regime, int rate, int total, string documentType)
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var shop = await CreateShopAsync(client);
        using var saved = await client.PutAsJsonAsync($"/api/shops/{shop}/tax-profile", new
        {
            taxRegime = regime,
            stateCode = "29",
            invoiceSeriesCode = "A",
            eInvoiceStatus = "BelowThreshold",
            gstNumber = TestTaxProfile.NewGstin(),
        }, Ct);
        Assert.Equal(regime, (await ReadSuccessAsync(saved)).GetProperty("salesGstMode").GetString());
        var line = await SeedServiceAsync(client, 100m, rate, hsn: "998313");
        object Preview(Line item) => new
        {
            items = new[] { PreviewLine(item) },
            saleDiscount = new { type = "None", value = 0m },
        };

        await AssertProblemAsync(await client.PostAsJsonAsync("/api/sales/preview", Preview(line with { HsnCode = "998311" }), Ct),
            HttpStatusCode.Conflict, "Sale.HsnCodeMismatch");
        using var response = await client.PostAsJsonAsync("/api/sales/preview", Preview(line), Ct);
        var preview = await ReadSuccessAsync(response);
        Assert.Equal((decimal)total, preview.GetProperty("totalAmount").GetDecimal());
        Assert.Equal((decimal)rate, preview.GetProperty("totalTaxAmount").GetDecimal());

        var posted = await PostSaleAsync(client, SaleRequest(line) with
        {
            PaidAmount = total,
            ExpectedTaxProfileRevision = preview.GetProperty("taxProfileRevision").GetInt32(),
        });
        var document = posted.GetProperty("document");
        Assert.Equal(documentType, document.GetProperty("documentType").GetString());
        Assert.Equal("998313", document.GetProperty("lines")[0].GetProperty("hsnOrSac").GetString());
    }

    private static object PreviewLine(Line line) => new
    {
        line.Barcode,
        line.BatchNumber,
        line.ItemName,
        line.CostPrice,
        line.SalesPrice,
        line.Mrp,
        line.InventoryBatchId,
        line.LineType,
        line.ServiceId,
        line.Quantity,
        line.TaxRatePercent,
        line.IsPriceIncludingTax,
        line.HsnCode,
        itemDiscount = new { type = "None", value = 0m },
    };

    private static async Task AssertZeroGstPreviewAsync(HttpClient client, object request, decimal expected, int sentPrice)
    {
        using var preview = await client.PostAsJsonAsync("/api/sales/preview", request, Ct);
        var data = await ReadSuccessAsync(preview);
        Assert.Equal(expected, data.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(0m, data.GetProperty("totalTaxAmount").GetDecimal());
        Assert.Equal(100m, data.GetProperty("lines")[0].GetProperty("preTaxAmountBeforeDiscount").GetDecimal());
        var warnings = data.GetProperty("warnings").EnumerateArray();
        if (sentPrice == 100)
        {
            Assert.Empty(warnings);
        }
        else
        {
            Assert.Contains(warnings, w => w.GetProperty("code").GetString() == "sale_preview.warning.client_price_mismatch");
        }
    }
}
