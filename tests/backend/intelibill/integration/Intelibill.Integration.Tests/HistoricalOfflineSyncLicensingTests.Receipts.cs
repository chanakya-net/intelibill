using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

public sealed partial class HistoricalOfflineSyncLicensingTests
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 10)]
    public async Task Offline_receipt_posts_its_original_zero_gst_amount_and_one_stock_movement(bool taxIncluded, int discount)
#pragma warning restore CA1506
    {
        var start = At("2027-01-20T12:00:00Z");
        var end = start.AddHours(1);
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var actor = await OpenHistoricalShopAsync(client, start, end);
        await using var db = Open(Migrator);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE inventory_batches SET tax_rate_percent = 18, tax_included = {taxIncluded}, sales_price = 100, mrp = 100
            WHERE shop_id = {actor.Shop}
            """, Ct);
        var sale = await IssuedInvoiceAsync(client, actor, start, end, "valid");

        var total = 100 - discount;
        SetZeroGstAmounts(sale, total, discount);
        sale["frozenReceipt"] = JsonSerializer.SerializeToNode(new
        {
            buyer = new
            {
                name = "Device buyer",
                phone = "9999999999",
                address = "Original address",
                stateCode = "29",
                stateName = "Karnataka"
            },
            lines = new[] { new { uom = "BOX", supplyClass = "Taxable" } },
        });

        _clock.Now = end.AddMinutes(5);
        var result = await SyncAsync(client, sale);
        Assert.Equal("created", result.GetProperty("status").GetString());
        Assert.Empty(result.GetProperty("warnings").EnumerateArray());
        Assert.Equal("duplicate", (await SyncAsync(client, sale)).GetProperty("status").GetString());

        var posted = await db.Sales.SingleAsync(x => x.ShopId == actor.Shop, Ct);
        Assert.Equal(((decimal)total, (decimal)total, 0m), (posted.PaidAmount, posted.TotalAmount, posted.TotalTaxAmount));
        Assert.Equal(sale["soldAt"]!.GetValue<DateTimeOffset>(), posted.SoldAt);
        Assert.Equal(sale["invoiceNumber"]!.GetValue<string>(), posted.InvoiceNumber);
        var document = Assert.IsType<IssuedInvoiceSnapshot>(posted.InvoiceDocument);
        Assert.Equal(InvoiceDocumentType.Receipt, document.DocumentType);
        Assert.Equal("PermitLeaseBinding merchant", document.Seller.LegalName);
        Assert.Equal("Original address", document.Buyer.Address);
        var line = Assert.Single(document.Lines);
        Assert.Equal(("BOX", 1m, (decimal)total, (decimal)discount), (line.Uom, line.Quantity, line.LineTotal, line.DiscountAmount));
        Assert.Null(line.HsnOrSac);
        Assert.Empty(line.TaxComponents);
        Assert.Single(await db.StockTransactions.Where(x => x.ShopId == actor.Shop && x.TransactionType == StockTransactionType.Out)
            .ToListAsync(Ct));
    }

    [Theory]
    [InlineData("Regular")]
    [InlineData("Composition")]
    public async Task Frozen_receipt_cannot_post_under_a_registered_lease(string taxRegime)
    {
        var start = At("2027-01-20T12:00:00Z");
        var end = start.AddHours(1);
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var actor = await OpenHistoricalShopAsync(client, start, end);
        using var profile = await client.PutAsJsonAsync($"/api/shops/{actor.Shop}/tax-profile", new
        {
            taxRegime,
            stateCode = "29",
            invoiceSeriesCode = "A",
            gstNumber = TestTaxProfile.NewGstin(),
            eInvoiceStatus = "BelowThreshold",
        }, Ct);
        await ReadSuccessAsync(profile);

        var sale = await IssuedInvoiceAsync(client, actor, start, end, "valid");
        sale["frozenReceipt"] = JsonSerializer.SerializeToNode(new
        {
            buyer = new { },
            lines = new[] { new { uom = "NOS", supplyClass = "Taxable" } },
        });

        _clock.Now = end.AddMinutes(5);
        var result = await SyncAsync(client, sale);
        Assert.Equal("Sale.FrozenReceiptRequiresUnregisteredLease", result.GetProperty("errors")[0].GetProperty("code").GetString());

        await using var db = Open(Migrator);
        Assert.False(await db.Sales.AnyAsync(x => x.ShopId == actor.Shop, Ct));
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task Offline_service_receipt_with_no_sac_posts_without_stock_changes()
#pragma warning restore CA1506
    {
        var start = At("2027-01-20T12:00:00Z");
        var end = start.AddHours(1);
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var actor = await OpenHistoricalShopAsync(client, start, end);
        using var created = await client.PostAsJsonAsync("/api/services", new
        {
            name = "Repair",
            price = 100,
            taxRatePercent = 18,
            taxIncluded = true,
            isActive = true,
        }, Ct);
        var service = await ReadSuccessAsync(created);
        var sale = await IssuedInvoiceAsync(client, actor, start, end, "valid");
        SetZeroGstAmounts(sale, total: 100, discount: 0);
        var item = sale["items"]![0]!;
        item["lineType"] = "Service";
        item["serviceId"] = service.GetProperty("serviceId").GetGuid();
        item["inventoryBatchId"] = Guid.Empty;
        item["barcode"] = service.GetProperty("code").GetString();
        item["batchNumber"] = "";
        item["itemName"] = "Repair";
        item["costPrice"] = 0;
        item["mrp"] = 0;
        item.AsObject().Remove("expiryEvidence");
        sale["frozenReceipt"] = JsonSerializer.SerializeToNode(new
        {
            buyer = new { },
            lines = new[] { new { uom = "NA", supplyClass = "Taxable" } },
        });

        _clock.Now = end.AddMinutes(5);
        var result = await SyncAsync(client, sale);
        Assert.Equal("created", result.GetProperty("status").GetString());
        Assert.Equal("duplicate", (await SyncAsync(client, sale)).GetProperty("status").GetString());

        await using var db = Open(Migrator);
        var posted = await db.Sales.SingleAsync(x => x.ShopId == actor.Shop, Ct);
        Assert.Equal((100m, 0m), (posted.TotalAmount, posted.TotalTaxAmount));
        var document = Assert.IsType<IssuedInvoiceSnapshot>(posted.InvoiceDocument);
        Assert.Equal(InvoiceDocumentType.Receipt, document.DocumentType);
        var line = Assert.Single(document.Lines);
        Assert.Null(line.HsnOrSac);
        Assert.Equal(("Repair", "NA", 1m), (line.Description, line.Uom, line.Quantity));
        Assert.False(await db.StockTransactions.AnyAsync(x => x.ShopId == actor.Shop && x.TransactionType == StockTransactionType.Out, Ct));
    }

    private static void SetZeroGstAmounts(JsonNode sale, int total, int discount)
    {
        sale["paidAmount"] = total;
        sale["totalAmount"] = total;
        sale["subtotalBeforeDiscount"] = 100;
        sale["totalBeforeDiscount"] = 100;
        sale["totalDiscountAmount"] = discount;
        sale["saleDiscountOverrideType"] = (int)InstantDiscountType.Flat;
        sale["saleDiscountOverrideValue"] = discount;
        var item = sale["items"]![0]!;
        item["salesPrice"] = 100;
        item["mrp"] = 100;
        item["preTaxAmountBeforeDiscount"] = 100;
        item["saleDiscountAmount"] = discount;
        item["taxableAmount"] = total;
        item["totalAmount"] = total;
    }
}
