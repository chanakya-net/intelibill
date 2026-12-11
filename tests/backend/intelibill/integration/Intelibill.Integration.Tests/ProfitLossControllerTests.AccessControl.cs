using ClosedXML.Excel;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using System.Text;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Intelibill.Integration.Tests;

public sealed partial class ProfitLossControllerTests
{
    [Fact]
    public async Task GetProfitLossReport_ReturnsPagedContractAndDefaultsLastSevenDays()
    {
        using var client = CreateClient();
        var (token, _) = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token, "PL Default Shop");
        var today = BusinessDates.Today;

        var barcode = UniqueBarcode();
        var batchId = await SetupInventoryAsync(client, ownerToken, barcode);

        var currentSale = await CreateSaleAsync(client, ownerToken, barcode, batchId, "Current Customer");
        var oldSale = await CreateSaleAsync(client, ownerToken, barcode, batchId, "Old Customer", DateTimeOffset.UtcNow.AddDays(-8));

        var report = await GetReportAsync(client, ownerToken);

        Assert.Equal(JsonValueKind.Array, report.GetProperty("items").ValueKind);
        var item = Assert.Single(report.GetProperty("items").EnumerateArray());
        Assert.Equal(1, report.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, report.GetProperty("pageNumber").GetInt32());
        Assert.Equal(20, report.GetProperty("pageSize").GetInt32());
        Assert.Equal(
            today.AddDays(-6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            report.GetProperty("appliedFilters").GetProperty("from").GetString());
        Assert.Equal(
            today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            report.GetProperty("appliedFilters").GetProperty("to").GetString());
        Assert.Equal("all", report.GetProperty("appliedFilters").GetProperty("type").GetString());
        Assert.Equal(20m, report.GetProperty("summary").GetProperty("netProfitAfterTax").GetDecimal());
        Assert.Equal(100m, report.GetProperty("summary").GetProperty("revenueIncludingTax").GetDecimal());
        Assert.Equal(80m, report.GetProperty("summary").GetProperty("totalCost").GetDecimal());
        Assert.Equal(25m, report.GetProperty("summary").GetProperty("averageMarginPercent").GetDecimal());

        Assert.Matches(FiscalInvoiceNumber, item.GetProperty("referenceNumber").GetString()!);
        Assert.Equal(25m, item.GetProperty("marginPercent").GetDecimal());
        Assert.Equal(20m, item.GetProperty("profitAfterTax").GetDecimal());
        Assert.Equal(80m, item.GetProperty("totalCost").GetDecimal());
        Assert.Equal(currentSale.InvoiceNumber, item.GetProperty("referenceNumber").GetString());
    }

    [Fact]
    public async Task GetProfitLossReport_ManagerCanAccessReport()
    {
        using var client = CreateClient();
        var (token, _) = await RegisterAsync(client);
        var (shopId, ownerToken) = await CreateShopAsync(client, token, "PL Manager Shop");
        var (_, managerEmail, managerPassword) = await AddShopUserAsync(client, ownerToken, shopId, "Manager");
        var managerToken = await LoginAsync(client, managerEmail, managerPassword);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales/profit-loss");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetProfitLossReport_StaffGetsForbidden()
    {
        using var client = CreateClient();
        var (token, _) = await RegisterAsync(client);
        var (shopId, ownerToken) = await CreateShopAsync(client, token, "PL Staff Shop");
        var (_, staffEmail, staffPassword) = await AddShopUserAsync(client, ownerToken, shopId, "Staff");
        var staffToken = await LoginAsync(client, staffEmail, staffPassword);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales/profit-loss");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetProfitLossReport_WithoutAuth_Returns401()
    {
        using var client = CreateClient();
        var response = await client.GetAsync("/api/sales/profit-loss");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetProfitLossReport_WithoutActiveShop_ReturnsForbidden()
    {
        using var client = CreateClient();
        var (token, _) = await RegisterAsync(client);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales/profit-loss");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetProfitLossReport_OtherShopIsolation_ReturnsEmpty()
    {
        using var client = CreateClient();
        var (tokenA, _) = await RegisterAsync(client);
        var (_, ownerTokenA) = await CreateShopAsync(client, tokenA, "PL Shop A");
        var barcode = UniqueBarcode();
        var batchId = await SetupInventoryAsync(client, ownerTokenA, barcode);
        await CreateSaleAsync(client, ownerTokenA, barcode, batchId, "Shop A Customer");

        var (tokenB, _) = await RegisterAsync(client);
        var (_, ownerTokenB) = await CreateShopAsync(client, tokenB, "PL Shop B");

        var report = await GetReportAsync(client, ownerTokenB);

        Assert.Equal(0, report.GetProperty("totalCount").GetInt32());
        Assert.Empty(report.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task GetProfitLossReport_PaginatesAndSummarizesAcrossFilteredRows()
    {
        using var client = CreateClient();
        var (token, _) = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token, "PL Paging Shop");
        var barcode = UniqueBarcode();
        var batchId = await SetupInventoryAsync(client, ownerToken, barcode);

        var sale1 = await CreateSaleAsync(client, ownerToken, barcode, batchId, "Alpha", DateTimeOffset.UtcNow.AddDays(-1));
        var sale2 = await CreateSaleAsync(client, ownerToken, barcode, batchId, "Beta");
        var today = BusinessDates.Today;
        var yesterday = today.AddDays(-1);

        var reportPage1 = await GetReportAsync(client, ownerToken, $"?from={yesterday:yyyy-MM-dd}&to={today:yyyy-MM-dd}&page=1&pageSize=1");
        var reportPage2 = await GetReportAsync(client, ownerToken, $"?from={yesterday:yyyy-MM-dd}&to={today:yyyy-MM-dd}&page=2&pageSize=1");

        Assert.Equal(2, reportPage1.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, reportPage1.GetProperty("items").GetArrayLength());
        Assert.Equal(2, reportPage1.GetProperty("summary").GetProperty("invoiceCount").GetInt32());
        Assert.Equal(40m, reportPage1.GetProperty("summary").GetProperty("netProfitAfterTax").GetDecimal());
        Assert.Equal(200m, reportPage1.GetProperty("summary").GetProperty("revenueIncludingTax").GetDecimal());
        Assert.Equal(160m, reportPage1.GetProperty("summary").GetProperty("totalCost").GetDecimal());
        Assert.Equal(25m, reportPage1.GetProperty("summary").GetProperty("averageMarginPercent").GetDecimal());
        Assert.Equal(
            sale2.InvoiceNumber,
            reportPage1.GetProperty("items").EnumerateArray().Single().GetProperty("referenceNumber").GetString());
        Assert.Equal(
            sale1.InvoiceNumber,
            reportPage2.GetProperty("items").EnumerateArray().Single().GetProperty("referenceNumber").GetString());
    }

    [Fact]
    public async Task GetProfitLossReport_AppliesTypeAndSearchFilters()
    {
        using var client = CreateClient();
        var (token, _) = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token, "PL Search Shop");
        var barcode = UniqueBarcode();
        var batchId = await SetupInventoryAsync(client, ownerToken, barcode);

        var sale = await CreateSaleAsync(client, ownerToken, barcode, batchId, "Customer One");
        var returnNumber = await CreateReturnAsync(client, ownerToken, sale.SaleId, sale.SaleItemId);
        var (_, adjustmentNumber) = await CreateAdjustmentAsync(
            client,
            ownerToken,
            batchId,
            InventoryAdjustmentDirection.Decrease,
            InventoryAdjustmentReason.Damaged,
            1m,
            "Damaged stock");

        var customerSearch = await GetReportAsync(client, ownerToken, "?search=Customer");
        var returnSearch = await GetReportAsync(client, ownerToken, $"?type=saleReturn&search={returnNumber}");
        var adjustmentSearch = await GetReportAsync(client, ownerToken, $"?type=inventoryAdjustment&search={adjustmentNumber}");
        var numericSearch = await GetReportAsync(client, ownerToken, "?type=sale&search=80");

        Assert.Equal(2, customerSearch.GetProperty("totalCount").GetInt32());
        // The return row's reference is "{invoice} / {return}", so each row names the sale's invoice.
        Assert.All(
            customerSearch.GetProperty("items").EnumerateArray(),
            row => Assert.StartsWith(sale.InvoiceNumber, row.GetProperty("referenceNumber").GetString()!, StringComparison.Ordinal));
        var returnRow = Assert.Single(returnSearch.GetProperty("items").EnumerateArray());
        Assert.Equal("SaleReturn", returnRow.GetProperty("rowType").GetString());
        var adjustmentRow = Assert.Single(adjustmentSearch.GetProperty("items").EnumerateArray());
        Assert.Equal(
            "InventoryAdjustment",
            adjustmentRow.GetProperty("rowType").GetString());
        var numericRow = Assert.Single(numericSearch.GetProperty("items").EnumerateArray());
        Assert.Equal(80m, numericRow.GetProperty("totalCost").GetDecimal());
    }

    [Fact]
    public async Task GetProfitLossReport_ReturnsReturnForSaleOutsideDefaultWindow()
    {
        using var client = CreateClient();
        var (token, _) = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token, "PL Cross Range Shop");
        var barcode = UniqueBarcode();
        var batchId = await SetupInventoryAsync(client, ownerToken, barcode);

        var oldSale = await CreateSaleAsync(client, ownerToken, barcode, batchId, "Old Customer", DateTimeOffset.UtcNow.AddDays(-8));
        var returnNumber = await CreateReturnAsync(client, ownerToken, oldSale.SaleId, oldSale.SaleItemId);

        var report = await GetReportAsync(client, ownerToken);
        var item = Assert.Single(report.GetProperty("items").EnumerateArray());

        Assert.Equal(1, report.GetProperty("totalCount").GetInt32());
        Assert.Equal("SaleReturn", item.GetProperty("rowType").GetString());
        Assert.Equal(oldSale.SaleId, item.GetProperty("saleId").GetGuid());
        Assert.Equal($"{oldSale.InvoiceNumber} / {returnNumber}", item.GetProperty("referenceNumber").GetString());
    }

    [Fact]
    public async Task GetProfitLossReport_SearchesAcrossAdjustedAmountAndCustomerName()
    {
        using var client = CreateClient();
        var (token, _) = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token, "PL Filter Shop");
        var barcode = UniqueBarcode();
        var batchId = await SetupInventoryAsync(client, ownerToken, barcode);
        await CreateSaleAsync(client, ownerToken, barcode, batchId, "Search Customer");

        var report = await GetReportAsync(client, ownerToken, "?search=Search");

        Assert.Equal(1, report.GetProperty("totalCount").GetInt32());
        var reportItem = Assert.Single(report.GetProperty("items").EnumerateArray());
        Assert.Equal("Search Customer", reportItem.GetProperty("partyName").GetString());
    }

    [Fact]
    public async Task ExportProfitLoss_WithoutAuth_Returns401()
    {
        using var client = CreateClient();

        var response = await client.GetAsync("/api/exports/profit-loss");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ExportProfitLoss_StaffGetsForbidden()
    {
        using var client = CreateClient();
        var (token, _) = await RegisterAsync(client);
        var (shopId, ownerToken) = await CreateShopAsync(client, token, "PL Export Staff Shop");
        var (_, staffEmail, staffPassword) = await AddShopUserAsync(client, ownerToken, shopId, "Staff");
        var staffToken = await LoginAsync(client, staffEmail, staffPassword);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/exports/profit-loss");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ExportProfitLoss_UsesActiveFiltersAndExportsAllMatchingRows()
    {
        using var client = CreateClient();
        var (token, _) = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token, "PL Export Shop");
        var barcode = UniqueBarcode();
        var batchId = await SetupInventoryAsync(client, ownerToken, barcode);

        // All rows belong to one captured business date, including runs around IST midnight.
        var saleInstant = DateTimeOffset.UtcNow;
        for (var index = 0; index < 21; index++)
        {
            await CreateSaleAsync(client, ownerToken, barcode, batchId, $"Customer {index + 1}", saleInstant);
        }

        var today = BusinessDates.Of(saleInstant);
        var response = await ExportProfitLossAsync(
            client,
            ownerToken,
            $"?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}&type=sale&search=Customer&format=xlsx");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);

        var fileName = GetFileName(response);
        Assert.Contains("pl-export-shop-profit-loss", fileName, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(".xlsx", fileName, StringComparison.OrdinalIgnoreCase);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var sheet = workbook.Worksheet("Profit & Loss");
        var headerRow = sheet.RowsUsed().First(row => row.Cell(1).GetString() == "Reference").RowNumber();
        var dataRows = sheet.RowsUsed().Where(
            row => row.RowNumber() > headerRow && !string.IsNullOrWhiteSpace(row.Cell(1).GetString())).ToList();

        Assert.Equal(21, dataRows.Count);
        Assert.All(dataRows, row => Assert.Matches(FiscalInvoiceNumber, row.Cell(1).GetString()));
    }

    [Fact]
    public async Task ExportProfitLoss_AppliesTypeAndSearchFilters()
    {
        using var client = CreateClient();
        var (token, _) = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token, "PL Export Filter Shop");
        var barcode = UniqueBarcode();
        var batchId = await SetupInventoryAsync(client, ownerToken, barcode);

        var sale = await CreateSaleAsync(client, ownerToken, barcode, batchId, "Filter Customer");
        var returnNumber = await CreateReturnAsync(client, ownerToken, sale.SaleId, sale.SaleItemId);
        var (_, adjustmentNumber) = await CreateAdjustmentAsync(
            client,
            ownerToken,
            batchId,
            InventoryAdjustmentDirection.Decrease,
            InventoryAdjustmentReason.Damaged,
            1m,
            "Damaged stock");

        var response = await ExportProfitLossAsync(
            client,
            ownerToken,
            $"?from={BusinessDates.Today:yyyy-MM-dd}&to={BusinessDates.Today:yyyy-MM-dd}&type=saleReturn&" +
            $"search={returnNumber}&format=xlsx");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var sheet = workbook.Worksheet("Profit & Loss");
        var headerRow = sheet.RowsUsed().First(row => row.Cell(1).GetString() == "Reference").RowNumber();
        var dataRows = sheet.RowsUsed().Where(
            row => row.RowNumber() > headerRow && !string.IsNullOrWhiteSpace(row.Cell(1).GetString())).ToList();

        var dataRow = Assert.Single(dataRows);
        Assert.Equal($"{sale.InvoiceNumber} / {returnNumber}", dataRow.Cell(1).GetString());
        Assert.Contains("Filter Customer", dataRow.Cell(4).GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(adjustmentNumber, dataRow.Cell(1).GetString(), StringComparison.OrdinalIgnoreCase);
    }
}
