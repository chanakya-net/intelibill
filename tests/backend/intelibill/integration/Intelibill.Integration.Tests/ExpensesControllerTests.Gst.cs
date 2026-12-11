using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class ExpensesControllerTests
{
    private const string ExpenseSupplierGstin = "29ABCDE1234F1ZW";

    [Fact]
    public async Task GstCorrectionReversesOriginalAndRecordsReplacementWithSameDocument()
    {
        using var client = await CreateGstExpenseClientAsync();
        var bookingDate = new DateOnly(2026, 4, 5);
        var original = await RecordGstExpenseAsync(client, bookingDate, Guid.NewGuid().ToString());
        var expenseId = original.GetProperty("id").GetGuid();
        Assert.Equal(9m, original.GetProperty("gst").GetProperty("cgst").GetDecimal());

        var correction = GstExpenseRequest(new DateOnly(2026, 5, 6), Guid.NewGuid().ToString());
        using var corrected = await client.PostAsJsonAsync($"/api/expenses/{expenseId}/correct", correction);
        corrected.EnsureSuccessStatusCode();
        var correctedBody = await corrected.Content.ReadFromJsonAsync<JsonElement>();
        var correctedId = correctedBody.GetProperty("id").GetGuid();

        using var retry = await client.PostAsJsonAsync($"/api/expenses/{expenseId}/correct", correction);
        retry.EnsureSuccessStatusCode();
        Assert.Equal(correctedId, (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());

        var detail = await client.GetFromJsonAsync<JsonElement>($"/api/expenses/{expenseId}");
        Assert.True(detail.GetProperty("isVoided").GetBoolean());
        Assert.Equal("INV/0017", detail.GetProperty("gst").GetProperty("billNumber").GetString());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = await db.GstInwardLines.Where(row => row.ExpenseId == expenseId || row.ExpenseId == correctedId).ToListAsync();
        Assert.Equal(3, rows.Count);
        var first = Assert.Single(rows, row => row.ExpenseId == expenseId && row.EntryKind == GstProjectionEntryKind.Original);
        var reversal = Assert.Single(rows, row => row.ReversesLineId == first.Id);
        Assert.Equal(-9m, reversal.Cgst);
        Assert.Equal(202604, reversal.ReturnPeriod);
        var replacement = Assert.Single(rows, row => row.ExpenseId == correctedId);
        Assert.Equal(9m, replacement.Cgst);
        Assert.Equal(202605, replacement.ReturnPeriod);
    }

    [Fact]
    public async Task ConcurrentExpensesWithSameNormalizedDocumentProduceOneInwardFact()
    {
        using var client = await CreateGstExpenseClientAsync();
        var date = new DateOnly(2026, 4, 5);
        var requests = await Task.WhenAll(
            client.PostAsJsonAsync("/api/expenses", GstExpenseRequest(date, Guid.NewGuid().ToString())),
            client.PostAsJsonAsync("/api/expenses", GstExpenseRequest(date.AddMonths(1), Guid.NewGuid().ToString(), "inv-17")));
        using var first = requests[0];
        using var second = requests[1];

        Assert.Single(requests, response => response.StatusCode == HttpStatusCode.Created);
        var duplicate = Assert.Single(requests, response => response.StatusCode == HttpStatusCode.Conflict);
        var problem = await duplicate.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Expense.GstBillDuplicate", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task PlainCorrectionReversesOriginalGstWithoutCreatingAReplacementEntry()
    {
        using var client = await CreateGstExpenseClientAsync();
        var date = new DateOnly(2026, 4, 5);
        var original = await RecordGstExpenseAsync(client, date, Guid.NewGuid().ToString());
        var originalId = original.GetProperty("id").GetGuid();

        using var result = await client.PostAsJsonAsync($"/api/expenses/{originalId}/correct", new
        {
            categoryName = "Services",
            amount = 100m,
            paidTo = "Test Supplier",
            expenseDate = date,
            treatment = "Operating",
            operationKey = Guid.NewGuid().ToString(),
        });
        result.EnsureSuccessStatusCode();
        var corrected = await result.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(corrected.TryGetProperty("gst", out _));

        var correctedId = corrected.GetProperty("id").GetGuid();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = await db.GstInwardLines.Where(row => row.ExpenseId == originalId || row.ExpenseId == correctedId).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal(originalId, row.ExpenseId));
        Assert.Equal(0m, rows.Sum(row => row.DocumentValue));
    }

    [Fact]
    public async Task StaleGstCorrectionCannotAddASecondReversal()
    {
        using var client = await CreateGstExpenseClientAsync();
        var date = new DateOnly(2026, 4, 5);
        var original = await RecordGstExpenseAsync(client, date, Guid.NewGuid().ToString());
        var originalId = original.GetProperty("id").GetGuid();
        var path = $"/api/expenses/{originalId}/correct";
        var first = GstExpenseRequest(date.AddMonths(1), Guid.NewGuid().ToString());
        var second = GstExpenseRequest(date.AddMonths(2), Guid.NewGuid().ToString());
        var responses = await Task.WhenAll(client.PostAsJsonAsync(path, first), client.PostAsJsonAsync(path, second));
        using var firstResponse = responses[0];
        using var secondResponse = responses[1];
        var successful = Assert.Single(responses, response => response.IsSuccessStatusCode);
        var rejected = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
        var rejectedBody = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Expense.AlreadyVoided", rejectedBody.GetProperty("title").GetString());

        var recorded = await successful.Content.ReadFromJsonAsync<JsonElement>();
        var winningRequest = ReferenceEquals(successful, firstResponse) ? first : second;
        using var replay = await client.PostAsJsonAsync(path, winningRequest);
        replay.EnsureSuccessStatusCode();
        var replayBody = await replay.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(recorded.GetProperty("id").GetGuid(), replayBody.GetProperty("id").GetGuid());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sourceRows = await db.GstInwardLines.Where(row => row.ExpenseId == originalId).ToListAsync();
        Assert.Single(sourceRows, row => row.EntryKind == GstProjectionEntryKind.Reversal);
        Assert.Equal(0m, sourceRows.Sum(row => row.DocumentValue));
    }

    [Fact]
    public async Task GstExpenseRejectsASupplierFromAnotherShop()
    {
        using var client = await CreateGstExpenseClientAsync();
        using var otherShopClient = await CreateGstExpenseClientAsync();
        using var supplierResponse = await otherShopClient.PostAsJsonAsync("/api/suppliers", new
        {
            name = "Private Supplier",
            address = "42 MG Road",
            city = "Bengaluru",
            stateCode = "29",
            pin = "560001",
            registrationType = "Regular",
            gstin = TestTaxProfile.NewGstin(),
            isActive = true,
        });
        supplierResponse.EnsureSuccessStatusCode();
        var supplier = await supplierResponse.Content.ReadFromJsonAsync<JsonElement>();
        var otherSupplierId = supplier.GetProperty("supplierId").GetGuid();

        var request = GstExpenseRequest(new DateOnly(2026, 4, 5), Guid.NewGuid().ToString(), supplierId: otherSupplierId);
        using var response = await client.PostAsJsonAsync("/api/expenses", request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var expenses = await client.GetFromJsonAsync<JsonElement>("/api/expenses");
        Assert.Equal(0, expenses.GetProperty("totalCount").GetInt32());
    }

    private async Task<HttpClient> CreateGstExpenseClientAsync()
    {
        var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var shopId = await GetShopIdFromTokenAsync(client, token);
        using var result = await client.PutAsJsonAsync($"/api/shops/{shopId}/tax-profile", new
        {
            taxRegime = "Regular",
            gstNumber = TestTaxProfile.NewGstin(),
            stateCode = "29",
            legalName = "Test Shop",
            eInvoiceStatus = "BelowThreshold",
        });
        result.EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<JsonElement> RecordGstExpenseAsync(HttpClient client, DateOnly date, string key)
    {
        using var result = await client.PostAsJsonAsync("/api/expenses", GstExpenseRequest(date, key));
        result.EnsureSuccessStatusCode();
        return await result.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static object GstExpenseRequest(
        DateOnly date,
        string key,
        string billNumber = "INV/0017",
        Guid? supplierId = null) => new
        {
            categoryName = "Services",
            amount = 118m,
            paidTo = "Test Supplier",
            expenseDate = date,
            treatment = "Operating",
            operationKey = key,
            gst = new
            {
                supplierId,
                supplierName = "Test Supplier",
                supplierGstin = ExpenseSupplierGstin,
                billNumber,
                billDate = new DateOnly(2026, 4, 5),
                hsnSac = "998313",
                reverseCharge = false,
                supplyClass = "Taxable",
                taxableValue = 100m,
                ratePercent = 18m,
                itcEligibility = "Eligible",
            },
        };
}
