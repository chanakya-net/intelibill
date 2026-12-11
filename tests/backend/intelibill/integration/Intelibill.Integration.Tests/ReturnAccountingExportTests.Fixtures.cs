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

public sealed partial class ReturnAccountingExportTests
{
    private sealed record Shop(HttpClient Client, string Token) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

    private sealed record SoldSale(Guid SaleId, string InvoiceNumber, Guid LineId, Guid BatchId);

    private sealed record TallyVoucher(
        string RemoteId,
        string Number,
        string Type,
        string Date,
        string Reference,
        string ReferenceDate,
        IReadOnlyList<(string Ledger, decimal Amount, bool IsDebit)> Lines);

    private sealed record AdjustmentRow(
        string Entry,
        string ReturnNumber,
        decimal OriginalReturnedValue,
        decimal FinancialAdjustment);

    private async Task<Shop> OpenShopAsync()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

        var enrolled = await client.EnrollAsync(new
        {
            email = $"return-accounting-{Guid.NewGuid():N}@test.com",
            password = "Pass123!Aa",
            firstName = "Return",
            lastName = "Owner",
        });
        enrolled.EnsureSuccessStatusCode();
        var token = (await enrolled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name = $"Shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
            gstNumber = TestTaxProfile.NewGstin(),
            taxProfile = TestTaxProfile.Regular,
        });
        using var created = await client.SendAsync(request);
        created.EnsureSuccessStatusCode();
        var shopToken = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        var shop = new Shop(client, shopToken);
        var id = new JwtSecurityToken(shopToken).Claims.Single(claim => claim.Type == "active_shop_id").Value;
        using var configured = await SendAsync(shop, HttpMethod.Put, $"/api/shops/{id}/tally-settings",
            new { companyName = "Returns QA", expectedVersion = 0 });
        configured.EnsureSuccessStatusCode();
        var version = (await configured.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32();
        using var mapped = await SendAsync(shop, HttpMethod.Put, $"/api/shops/{id}/tally-profile/ledger-mappings", new
        {
            version,
            mappings = new[]
            {
                new { role = "UnknownTender", qualifier = "", ledgerName = "Unallocated Tender Clearing", parentGroup = "Bank Accounts" },
            },
        });
        mapped.EnsureSuccessStatusCode();
        return shop;
    }

    private static async Task<HttpResponseMessage> SendAsync(Shop shop, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", shop.Token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await shop.Client.SendAsync(request);
    }

    private static async Task<Guid> AddCustomerAsync(Shop shop)
    {
        using var customer = await SendAsync(shop, HttpMethod.Post, "/api/customers", new
        {
            name = "Due Customer",
            phoneNumber = "+919812345678",
            address = (string?)null,
            isActive = true,
            creditLimit = 1_000_000m,
            creditPolicyMode = "Enforced",
        });
        customer.EnsureSuccessStatusCode();
        return (await customer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("customerId").GetGuid();
    }

    /// <summary>One goods line at the given price + 18% GST, paid in cash or partly on the customer's account.</summary>
    private async Task<SoldSale> SellGoodsAsync(
        Shop shop,
        Guid? customerId = null,
        decimal? paid = null,
        decimal quantity = 1m,
        decimal salesPrice = 100m)
    {
        var barcode = $"RA-{Guid.NewGuid():N}";
        var itemName = $"Return Item {barcode[3..11]}";
        var unitCost = Math.Round(salesPrice * 0.8m, 2, MidpointRounding.AwayFromZero);
        using var stock = await SendAsync(shop, HttpMethod.Post, "/api/inventory/inbound", new
        {
            itemName,
            barcode,
            itemDescription = (string?)null,
            hsnCode = "1006",
            uom = "pcs",
            batchNumber = "B-001",
            quantity = 10m,
            totalPurchaseCost = unitCost * 10m,
            mrp = 120m,
            salesPrice,
            taxRatePercent = 18m,
            taxIncluded = false,
            purchaseTaxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId = (Guid?)null,
            referenceNumber = (string?)null,
            notes = (string?)null,
            performedAt = (DateTimeOffset?)null,
        });
        stock.EnsureSuccessStatusCode();
        var batchId = (await stock.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("inventoryBatchId").GetGuid();

        var taxable = Math.Round(quantity * salesPrice, 2, MidpointRounding.AwayFromZero);
        var total = taxable + Math.Round(taxable * 0.18m, 2, MidpointRounding.AwayFromZero);
        var paidAmount = paid ?? total;
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/sales", new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId,
            customerName = customerId.HasValue ? "Due Customer" : "Walk-in Customer",
            customerPhone = customerId.HasValue ? "+919812345678" : "+919876543210",
            paymentMethod = paidAmount < total ? (int)PaymentMethod.Credit : (int)PaymentMethod.Cash,
            paidAmount,
            dueAmount = total - paidAmount,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-001",
                    itemName,
                    quantity,
                    costPrice = unitCost,
                    salesPrice,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            },
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, content);
        var saleId = JsonSerializer.Deserialize<JsonElement>(content).GetProperty("saleId").GetGuid();

        return await QueryAsync(async db =>
        {
            var sale = await db.Sales.AsNoTracking().Include(s => s.Items).SingleAsync(s => s.Id == saleId);
            return new SoldSale(sale.Id, sale.InvoiceNumber, sale.Items.Single().Id, batchId);
        });
    }

    private static object Line(Guid saleItemId, decimal? approvedRefundAmount = null, string? notes = null, decimal quantity = 1m) => new
    {
        saleItemId,
        quantity,
        lineType = (int)SaleLineType.Goods,
        condition = (int)SaleReturnCondition.Restockable,
        approvedRefundAmount,
        notes,
    };

    /// <summary>Records a return through the API and answers its id.</summary>
    private async Task<Guid> RecordReturnAsync(Shop shop, SoldSale sale, ReturnPayoutDestination? destination, object line)
    {
        var earlier = await QueryAsync(db => db.SaleReturns.Where(r => r.SaleId == sale.SaleId).Select(r => r.Id).ToListAsync());
        using var response = await SendAsync(shop, HttpMethod.Post, $"/api/sales/{sale.SaleId}/returns", new
        {
            payoutDestination = (int?)destination,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = (string?)null,
            creditNoteReason = destination == ReturnPayoutDestination.CreditNote ? "Store credit" : null,
            items = new[] { line },
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);

        return await QueryAsync(db => db.SaleReturns
            .Where(r => r.SaleId == sale.SaleId && !earlier.Contains(r.Id))
            .Select(r => r.Id)
            .SingleAsync());
    }

    // ── Exports ─────────────────────────────────────────────────────────────────

    private static Task<HttpResponseMessage> ExportAsync(Shop shop, string format, DateOnly from, DateOnly to, string level = "summary") =>
        SendAsync(
            shop,
            HttpMethod.Get,
            $"/api/exports/sales?format={format}&level={level}&startDate={from:yyyy-MM-dd}&endDate={to:yyyy-MM-dd}");

    private static async Task<IReadOnlyList<TallyVoucher>> TallyVouchersAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var response = await SendAsync(shop, HttpMethod.Get,
            $"/api/exports/tally?scope=All&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, Encoding.UTF8.GetString(bytes));

        return TallyImportXml.ReadVouchers(bytes)
            .Descendants("VOUCHER")
            .Select(v => new TallyVoucher(
                (string)v.Attribute("REMOTEID")!,
                (string)v.Element("VOUCHERNUMBER")!,
                (string)v.Attribute("VCHTYPE")!,
                (string)v.Element("DATE")!,
                (string)v.Element("REFERENCE")!,
                (string)v.Element("REFERENCEDATE")!,
                TallyImportXml.ReadVoucherLines(v)))
            .ToList();
    }

    private static async Task<IReadOnlyList<AdjustmentRow>> XlsxAdjustmentRowsAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var response = await ExportAsync(shop, "xlsx", from, to);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var stream = new MemoryStream(await response.Content.ReadAsByteArrayAsync());
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet("Return Adjustments");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Posting Date").RowNumber();

        var rows = new List<AdjustmentRow>();
        for (var row = header + 1; !sheet.Cell(row, 3).IsEmpty(); row++)
        {
            rows.Add(new AdjustmentRow(
                sheet.Cell(row, 2).GetString(),
                sheet.Cell(row, 3).GetString(),
                sheet.Cell(row, 6).GetValue<decimal>(),
                sheet.Cell(row, 7).GetValue<decimal>()));
        }

        return rows;
    }

    private static async Task<JsonElement> ProfitLossAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var response = await SendAsync(shop, HttpMethod.Get,
            $"/api/sales/profit-loss?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}&type=saleReturn&pageSize=100");
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        return JsonSerializer.Deserialize<JsonElement>(content);
    }

    // ── Reads ───────────────────────────────────────────────────────────────────

    private async Task<T> QueryAsync<T>(Func<ApplicationDbContext, Task<T>> query)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private Task<int> ExecuteAsync(Func<ApplicationDbContext, Task<int>> command) => QueryAsync(command);

    private Task<SaleReturn> LoadReturnAsync(Guid returnId) =>
        QueryAsync(db => db.SaleReturns
            .AsNoTracking()
            .Include(r => r.Items)
            .Include(r => r.Settlements)
            .SingleAsync(r => r.Id == returnId));

    private static (decimal Taxable, decimal Tax, decimal NonTax) Split(SaleReturn saleReturn) =>
        (saleReturn.AdjustmentTaxableAmount!.Value, saleReturn.AdjustmentTaxAmount!.Value, saleReturn.AdjustmentNonTaxAmount!.Value);

    private Task<decimal> BatchQuantityAsync(Guid batchId) =>
        QueryAsync(db => db.InventoryBatches.Where(b => b.Id == batchId).Select(b => b.Quantity).SingleAsync());
}
