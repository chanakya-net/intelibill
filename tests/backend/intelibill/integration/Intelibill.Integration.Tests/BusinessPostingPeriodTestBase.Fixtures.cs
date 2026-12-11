using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Posting;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Intelibill.Integration.Tests;

public abstract partial class BusinessPostingPeriodTestBase
{
    private protected sealed record Shop(HttpClient Client, string Token, Guid ShopId, Guid UserId, string Email) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

    private protected sealed record Stock(string Barcode, string ItemName, Guid BatchId);

    private protected sealed record SaleRow(string InvoiceNumber);

    private protected sealed record AdjustmentRow(string Entry, string Invoice);

    private protected sealed record TallyVoucher(string Number, string Type, string Date);

    // Sign-in runs on the real clock; the clock only moves once the token exists.
    private protected async Task<Shop> OpenShopAsync(string? gstin = null, string? invoiceSeriesCode = null)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

        var email = $"business-period-{Guid.NewGuid():N}@test.com";
        var enrolled = await client.EnrollAsync(new
        {
            email,
            password = "Pass123!Aa",
            firstName = "Period",
            lastName = "Owner",
        });
        enrolled.EnsureSuccessStatusCode();
        var enrolledBody = await enrolled.Content.ReadFromJsonAsync<JsonElement>();
        var token = enrolledBody.GetProperty("accessToken").GetString()!;

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name = $"Shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
            gstNumber = gstin ?? TestTaxProfile.NewGstin(),
            taxProfile = invoiceSeriesCode is null
                ? TestTaxProfile.Regular
                : new { stateCode = "29", taxRegime = "Regular", eInvoiceStatus = "BelowThreshold", invoiceSeriesCode },
        });
        using var created = await client.SendAsync(request);
        created.EnsureSuccessStatusCode();
        var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
        var shopToken = createdBody.GetProperty("accessToken").GetString()!;
        var claims = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(shopToken).Claims.ToList();
        var shopId = Guid.Parse(claims.Single(c => c.Type == "active_shop_id").Value);
        var userId = Guid.Parse(claims.Single(c => c.Type is "sub" or "nameid" or System.Security.Claims.ClaimTypes.NameIdentifier).Value);
        return new Shop(client, shopToken, shopId, userId, email);
    }

    private protected static async Task<HttpResponseMessage> SendAsync(Shop shop, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", shop.Token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await shop.Client.SendAsync(request);
    }

    private protected static async Task<JsonDocument> GetJsonAsync(Shop shop, string path)
    {
        using var response = await SendAsync(shop, HttpMethod.Get, path);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        return JsonDocument.Parse(content);
    }

    private protected static async Task<Guid> AddCustomerAsync(Shop shop)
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

    /// <summary>Plenty of one item at 100 + 18% GST, so a sale is Rs 118.</summary>
    private protected static async Task<Stock> StockAsync(Shop shop)
    {
        var barcode = $"BP-{Guid.NewGuid():N}";
        var itemName = $"Period Item {barcode[3..11]}";
        using var stock = await SendAsync(shop, HttpMethod.Post, "/api/inventory/inbound", new
        {
            itemName,
            barcode,
            itemDescription = (string?)null,
            hsnCode = "1006",
            uom = "pcs",
            batchNumber = "B-001",
            quantity = 100m,
            totalPurchaseCost = 8000m,
            mrp = 120m,
            salesPrice = 100m,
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
        var content = await stock.Content.ReadAsStringAsync();
        Assert.True(stock.IsSuccessStatusCode, content);
        var batchId = JsonSerializer.Deserialize<JsonElement>(content).GetProperty("inventoryBatchId").GetGuid();
        return new Stock(barcode, itemName, batchId);
    }

    /// <summary>One Rs 118 sale at the current clock; answers its invoice number.</summary>
    private protected async Task<string> SellAsync(Shop shop, Stock stock, Guid? customerId = null, decimal paid = 118m)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/sales", new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId,
            customerName = customerId.HasValue ? "Due Customer" : "Walk-in Customer",
            customerPhone = customerId.HasValue ? "+919812345678" : "+919876543210",
            paymentMethod = paid < 118m ? (int)PaymentMethod.Credit : (int)PaymentMethod.Cash,
            paidAmount = paid,
            dueAmount = 118m - paid,
            items = new[]
            {
                new
                {
                    barcode = stock.Barcode,
                    batchNumber = "B-001",
                    itemName = stock.ItemName,
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = stock.BatchId,
                },
            },
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, content);
        var saleId = JsonSerializer.Deserialize<JsonElement>(content).GetProperty("saleId").GetGuid();
        return await QueryAsync(db => db.Sales.AsNoTracking().Where(s => s.Id == saleId).Select(s => s.InvoiceNumber).SingleAsync());
    }

    private protected async Task<Guid> ReturnAsync(Shop shop, string invoiceNumber)
    {
        var (saleId, lineId) = await QueryAsync(async db =>
        {
            var sale = await db.Sales.AsNoTracking().Include(s => s.Items).SingleAsync(s => s.InvoiceNumber == invoiceNumber);
            return (sale.Id, sale.Items.Single().Id);
        });
        using var response = await SendAsync(shop, HttpMethod.Post, $"/api/sales/{saleId}/returns", new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = (string?)null,
            creditNoteReason = (string?)null,
            items = new[]
            {
                new
                {
                    saleItemId = lineId,
                    quantity = 1m,
                    lineType = (int)SaleLineType.Goods,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = (decimal?)null,
                    notes = (string?)null,
                },
            },
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        return await QueryAsync(db => db.SaleReturns.AsNoTracking().Where(r => r.SaleId == saleId).Select(r => r.Id).SingleAsync());
    }

    // ── Reads ───────────────────────────────────────────────────────────────────

    private protected static async Task<IReadOnlyList<SaleRow>> SalesListAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var body = await GetJsonAsync(shop, $"/api/sales?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}&pageSize=100");
        return body.RootElement.GetProperty("items").EnumerateArray()
            .Select(i => new SaleRow(i.GetProperty("invoiceNumber").GetString()!))
            .ToList();
    }

    private protected static Task<HttpResponseMessage> ExportAsync(Shop shop, string format, DateOnly from, DateOnly to) =>
        SendAsync(
            shop,
            HttpMethod.Get,
            $"/api/exports/sales?format={format}&level=summary&startDate={from:yyyy-MM-dd}&endDate={to:yyyy-MM-dd}");

    private protected static async Task<IReadOnlyList<TallyVoucher>> TallyVouchersAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var response = await SendAsync(shop, HttpMethod.Get,
            $"/api/exports/tally?scope=All&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, Encoding.UTF8.GetString(bytes));
        return TallyImportXml.ReadVouchers(bytes).Descendants("VOUCHER")
            .Select(v => new TallyVoucher((string)v.Element("VOUCHERNUMBER")!, (string)v.Attribute("VCHTYPE")!, (string)v.Element("DATE")!))
            .ToList();
    }

    private protected static async Task<XLWorkbook> WorkbookAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var response = await ExportAsync(shop, "xlsx", from, to);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
    }

    private protected static async Task<IReadOnlyList<string>> XlsxSaleNumbersAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var workbook = await WorkbookAsync(shop, from, to);
        var sheet = workbook.Worksheets.First(w => w.Name != "Return Adjustments");
        var header = sheet.RowsUsed().First(r => r.CellsUsed().Any(c => c.GetString() == "Invoice #"));
        var column = header.CellsUsed().First(c => c.GetString() == "Invoice #").Address.ColumnNumber;
        var numbers = new List<string>();
        for (var row = header.RowNumber() + 1; !sheet.Cell(row, column).IsEmpty(); row++)
        {
            numbers.Add(sheet.Cell(row, column).GetString());
        }

        return numbers.Where(n => n != "Returns on earlier sales").ToList();
    }

    private protected static async Task<IReadOnlyList<AdjustmentRow>> XlsxAdjustmentRowsAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var workbook = await WorkbookAsync(shop, from, to);
        var sheet = workbook.Worksheet("Return Adjustments");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Posting Date").RowNumber();
        var rows = new List<AdjustmentRow>();
        for (var row = header + 1; !sheet.Cell(row, 3).IsEmpty(); row++)
        {
            rows.Add(new AdjustmentRow(sheet.Cell(row, 2).GetString(), sheet.Cell(row, 4).GetString()));
        }

        return rows;
    }

    private protected Task<Guid> SaleIdAsync(string invoice) =>
        QueryAsync(db => db.Sales.AsNoTracking().Where(x => x.InvoiceNumber == invoice).Select(x => x.Id).SingleAsync());

    private protected Task<Guid> SaleLineIdAsync(string invoice) =>
        QueryAsync(
            db => db.Sales.AsNoTracking().Where(x => x.InvoiceNumber == invoice).SelectMany(x => x.Items).Select(i => i.Id).SingleAsync());

    private protected static async Task<string> ProfitLossBodyAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var response = await SendAsync(
            shop,
            HttpMethod.Get,
            $"/api/sales/profit-loss?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}&pageSize=100");
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        return content;
    }

    /// <summary>Every cell of the June sales export, as text; equal before and after means the same totals.</summary>
    private protected static async Task<IReadOnlyList<string>> JuneSalesDatasetAsync(Shop shop)
    {
        using var workbook = await WorkbookAsync(shop, June1, June30);
        return workbook.Worksheets
            .SelectMany(w => w.CellsUsed()
                .Where(c => w.Cell(c.Address.RowNumber, 1).GetString() != "Generated:") // the export stamps when it ran
                .Select(c => $"{w.Name}!{c.Address}={c.GetString()}"))
            .ToList();
    }

    private protected async Task<T> QueryAsync<T>(Func<ApplicationDbContext, Task<T>> query)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }
}
