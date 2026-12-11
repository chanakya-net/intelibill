using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class SalesExportsControllerTests
{
    [Fact]
    public async Task ExportSales_WithoutAuth_Returns401()
    {
        using var client = CreateClient();
        var response = await client.GetAsync("/api/exports/sales");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ExportSales_WithoutActiveShop_Returns403()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/exports/sales");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ExportSales_AsStaff_Returns403()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (shopId, ownerScopedToken) = await CreateShopAsync(client, ownerToken, "Staff Shop");

        var staff = await AddShopUserAsync(client, ownerScopedToken, shopId, "Staff");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/exports/sales");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staff.RoleToken);

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ExportSales_AsOwner_ReturnsSuccess()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (_, ownerScopedToken) = await CreateShopAsync(client, ownerToken, "Owner Shop");

        var barcode = UniqueBarcode();
        await CreateSaleAsync(client, ownerScopedToken, barcode);

        var today = BusinessDates.Today;
        var response = await ExportSalesAsync(
            client,
            ownerScopedToken,
            "xlsx",
            "summary",
            today.AddDays(-1),
            today);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);
        Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task ExportSales_AsManager_ReturnsSuccess()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (shopId, ownerScopedToken) = await CreateShopAsync(client, ownerToken, "Manager Shop");

        var manager = await AddShopUserAsync(client, ownerScopedToken, shopId, "Manager");
        var barcode = UniqueBarcode();
        await CreateSaleAsync(client, ownerScopedToken, barcode);

        var today = BusinessDates.Today;
        var response = await ExportSalesAsync(
            client,
            manager.RoleToken,
            "xlsx",
            "summary",
            today.AddDays(-1),
            today);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);
        Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task ExportSales_WithoutDateFilters_UsesDefaultLast30DaysWindow()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (_, ownerScopedToken) = await CreateShopAsync(client, ownerToken, "Default Window Shop");

        var barcode = UniqueBarcode();
        await CreateSaleAsync(client, ownerScopedToken, barcode);

        var today = BusinessDates.Today;
        var defaultStartDate = today.AddDays(-29);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/exports/sales?format=xlsx");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerScopedToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);

        var fileName = GetFileName(response);
        var expectedShopName = GetSanitizedShopName("Default Window Shop");
        var expectedSegment = $"{expectedShopName}-sales-summary-{defaultStartDate:yyyy-MM-dd}-to-{today:yyyy-MM-dd}";
        Assert.Contains(expectedSegment, fileName, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(".xlsx", fileName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExportSales_WithUnsupportedFormat_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (_, ownerScopedToken) = await CreateShopAsync(client, ownerToken, "Validation Shop");

        var today = BusinessDates.Today;
        var response = await ExportSalesAsync(
            client,
            ownerScopedToken,
            "csv",
            "summary",
            today.AddDays(-1),
            today);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ExportSales_WithUnsupportedLevel_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (_, ownerScopedToken) = await CreateShopAsync(client, ownerToken, "Validation Shop");

        var today = BusinessDates.Today;
        var response = await ExportSalesAsync(
            client,
            ownerScopedToken,
            "xlsx",
            "detail",
            today.AddDays(-1),
            today);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ExportSales_WithStartDateAfterEndDate_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (_, ownerScopedToken) = await CreateShopAsync(client, ownerToken, "Validation Shop");

        var today = BusinessDates.Today;
        var response = await ExportSalesAsync(
            client,
            ownerScopedToken,
            "xlsx",
            "summary",
            today,
            today.AddDays(-1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ExportSales_WithDateRangeExceeding366Days_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (_, ownerScopedToken) = await CreateShopAsync(client, ownerToken, "Validation Shop");

        var today = BusinessDates.Today;
        var response = await ExportSalesAsync(
            client,
            ownerScopedToken,
            "xlsx",
            "summary",
            today.AddDays(-367),
            today);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ".xlsx")]
    [InlineData("pdf", "application/pdf", ".pdf")]
    public async Task ExportSales_SupportedFormats_ReturnsExpectedHeadersAndFilename(
        string format,
        string expectedContentType,
        string expectedExtension)
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var shopName = "Sales Export (Main)";
        var (_, ownerScopedToken) = await CreateShopAsync(client, ownerToken, shopName);

        var barcode = UniqueBarcode();
        await CreateSaleAsync(client, ownerScopedToken, barcode);

        var startDate = BusinessDates.Today.AddDays(-1);
        var endDate = BusinessDates.Today;
        var response = await ExportSalesAsync(client, ownerScopedToken, format, "summary", startDate, endDate);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expectedContentType, response.Content.Headers.ContentType?.MediaType);
        Assert.NotNull(response.Content.Headers.ContentType);

        var fileName = GetFileName(response);
        Assert.NotEmpty(fileName);

        var expectedShopName = GetSanitizedShopName(shopName);
        var expectedSegment = $"{expectedShopName}-sales-summary-{startDate:yyyy-MM-dd}-to-{endDate:yyyy-MM-dd}";
        Assert.Contains(expectedSegment, fileName, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(expectedExtension, fileName, StringComparison.OrdinalIgnoreCase);

        Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task TallyExport_WalkInModeChangeCancelsObsoleteReceiptAndAltersOriginalSale()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (shopId, token) = await CreateShopAsync(client, ownerToken, "Walk-in change");
        var (saleId, _) = await CreateSaleAsync(client, token, UniqueBarcode());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        await SetWalkInAsync(client, shopId, "WalkInDebtor", 0);
        var first = await TrackTallyTodayAsync(client);
        var receipt = Assert.Single(first.Descendants("VOUCHER"), row => row.Attribute("VCHTYPE")?.Value == "Receipt");
        Assert.Equal($"{saleId:D}-walkin-payment", receipt.Attribute("REMOTEID")?.Value);

        await SetWalkInAsync(client, shopId, "CashLedger", 1);
        var changed = await TrackTallyTodayAsync(client);
        var sale = Assert.Single(changed.Descendants("VOUCHER"), row => row.Attribute("REMOTEID")?.Value == saleId.ToString("D"));
        var cancelled = Assert.Single(
            changed.Descendants("VOUCHER"),
            row => row.Attribute("REMOTEID")?.Value == $"{saleId:D}-walkin-payment");

        Assert.Equal("Alter", sale.Attribute("ACTION")?.Value);
        Assert.Equal("Cash", sale.Element("PARTYLEDGERNAME")?.Value);
        Assert.Equal("Cancel", cancelled.Attribute("ACTION")?.Value);
        Assert.Empty((await TrackTallyTodayAsync(client)).Descendants("VOUCHER"));
    }

    private static async Task SetWalkInAsync(HttpClient client, Guid shopId, string walkInHandling, int version)
    {
        using var response = await client.PutAsJsonAsync($"/api/shops/{shopId}/tally-profile", new
        {
            companyName = "Walk-in QA",
            invoiceMode = "AccountsOnly",
            walkInHandling,
            salesLedgerMode = "Single",
            defaultGodownName = "Main Location",
            version,
        });
        response.EnsureSuccessStatusCode();
    }

    private static async Task<System.Xml.Linq.XDocument> TrackTallyTodayAsync(HttpClient client)
    {
        var today = BusinessDates.Today;
        using var response = await client.PostAsJsonAsync("/api/exports/tally/batches",
            new { from = today, to = today, scope = "All", mode = "OnlyNew" });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return TallyImportXml.ReadVouchers(await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task TallyExport_ReturnsSalesAndCreditNoteVouchersForSeededReturns()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (shopId, ownerScopedToken) = await CreateShopAsync(client, ownerToken, "Return Mix Shop");

        var barcode = UniqueBarcode();
        var (saleId, saleItemId) = await CreateSaleAsync(client, ownerScopedToken, barcode);

        using var returnRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        returnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerScopedToken);
        returnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Return for seeded sale",
            items = new[]
            {
                new
                {
                    saleItemId,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = 118m,
                    notes = (string?)null,
                }
            }
        });

        var returnResponse = await client.SendAsync(returnRequest);
        returnResponse.EnsureSuccessStatusCode();

        var startDate = BusinessDates.Today.AddDays(-1);
        var endDate = BusinessDates.Today;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerScopedToken);
        using var settings = await client.PutAsJsonAsync(
            $"/api/shops/{shopId}/tally-settings", new { companyName = "Return Mix Tally", expectedVersion = 0 });
        settings.EnsureSuccessStatusCode();
        using var response = await client.GetAsync($"/api/exports/tally?scope=All&from={startDate:yyyy-MM-dd}&to={endDate:yyyy-MM-dd}");

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.NotEmpty(bytes);
        var package = TallyImportXml.ReadPackage(bytes);
        var voucherTypes = package.Vouchers
            .Descendants("VOUCHER")
            .Select(v => (string)v.Attribute("VCHTYPE")!)
            .ToList();

        Assert.Contains("Sales", voucherTypes);
        Assert.Contains("Credit Note", voucherTypes);
    }
}
