using System.Net;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class ItemsCatalogAndBarcodeTests(PostgreSqlTestFixture fixture) : ItemsControllerTestBase(fixture)
{
    [Fact]
    public async Task AddItem_AsOwner_Returns200()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var barcode = $"ITM-{Guid.NewGuid():N}";

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            name = "Rice",
            barcode,
            description = "Premium quality",
            uom = "kg",
            isActive = true,
            hsnCode = "10063090",
            defaultTaxRatePercent = 5m,
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Rice", body.GetProperty("name").GetString());
        Assert.Equal(barcode, body.GetProperty("barcode").GetString());
        Assert.Equal("10063090", body.GetProperty("hsnCode").GetString());
        Assert.Equal(5m, body.GetProperty("defaultTaxRatePercent").GetDecimal());
        Assert.False(body.GetProperty("defaultTaxIncluded").GetBoolean());
    }

    [Fact]
    public async Task AddItem_WithInvalidHsnAndTax_Returns400()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            name = "Rice",
            barcode = $"ITM-{Guid.NewGuid():N}",
            description = "Premium quality",
            uom = "kg",
            isActive = true,
            hsnCode = "ABC",
            defaultTaxRatePercent = 101m,
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task StreamItems_AsOwner_ReturnsNdjsonAnd200()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/items/stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/x-ndjson; charset=utf-8", response.Content.Headers.ContentType?.ToString());
    }

    [Fact]
    public async Task AddItem_WithDuplicateBarcode_Returns409()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var barcode = $"ITM-{Guid.NewGuid():N}";

        using var firstRequest = new HttpRequestMessage(HttpMethod.Post, "/api/items");
        firstRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        firstRequest.Content = JsonContent.Create(new
        {
            name = "Rice",
            barcode,
            description = "Premium quality",
            uom = "kg",
            isActive = true,
        });
        var firstResponse = await client.SendAsync(firstRequest);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);

        using var secondRequest = new HttpRequestMessage(HttpMethod.Post, "/api/items");
        secondRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        secondRequest.Content = JsonContent.Create(new
        {
            name = "Rice 2",
            barcode,
            description = "Another",
            uom = "kg",
            isActive = true,
        });

        var secondResponse = await client.SendAsync(secondRequest);

        Assert.Equal(HttpStatusCode.Conflict, secondResponse.StatusCode);
    }

    [Fact]
    public async Task GenerateItemBarcode_AsOwner_Returns200WithShopScopedCode()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items/barcodes/generate");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var barcode = body.GetProperty("barcode").GetString()!;

        Assert.Matches(@"^IB-\d{6}$", barcode);

        using var scopedRequest = new HttpRequestMessage(HttpMethod.Post, "/api/items/barcodes/generate");
        scopedRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var secondResponse = await client.SendAsync(scopedRequest);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        var secondBody = await secondResponse.Content.ReadFromJsonAsync<JsonElement>();
        var secondBarcode = secondBody.GetProperty("barcode").GetString()!;
        Assert.Equal("IB-000002", secondBarcode);
    }

    [Fact]
    public async Task GenerateItemBarcode_AsManager_Returns200()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var (shopId, ownerToken) = await CreateShopAsyncWithId(client, token);
        var (_, email, password) = await AddUserAsync(client, ownerToken, shopId, "Manager");
        var managerToken = await LoginAsync(client, email, password);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items/barcodes/generate");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("IB-000001", body.GetProperty("barcode").GetString());
    }

    [Fact]
    public async Task GenerateItemBarcode_AsStaff_ReturnsForbidden()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var (shopId, ownerToken) = await CreateShopAsyncWithId(client, token);
        var (_, staffEmail, staffPassword) = await AddUserAsync(client, ownerToken, shopId, "Staff");
        var staffToken = await LoginAsync(client, staffEmail, staffPassword);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items/barcodes/generate");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GenerateItemBarcode_IsShopScopedAcrossShops()
    {
        using var client = CreateClient();
        var (email, token) = await RegisterWithEmailAsync(client);
        var (_, ownerTokenShopA) = await CreateShopAsyncWithId(client, token);
        // Shop B belongs to a second device: one session is scoped to one shop, so a token for A
        // and a token for B cannot come from the same sign-in.
        var (_, ownerTokenShopB) = await CreateShopAsyncWithId(client, await SignInAsync(client, email));

        using var requestShopA = new HttpRequestMessage(HttpMethod.Post, "/api/items/barcodes/generate");
        requestShopA.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerTokenShopA);
        var responseShopA = await client.SendAsync(requestShopA);
        Assert.Equal(HttpStatusCode.OK, responseShopA.StatusCode);
        var bodyShopA = await responseShopA.Content.ReadFromJsonAsync<JsonElement>();
        var barcodeShopA = bodyShopA.GetProperty("barcode").GetString()!;

        using var requestShopB = new HttpRequestMessage(HttpMethod.Post, "/api/items/barcodes/generate");
        requestShopB.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerTokenShopB);
        var responseShopB = await client.SendAsync(requestShopB);
        Assert.Equal(HttpStatusCode.OK, responseShopB.StatusCode);
        var bodyShopB = await responseShopB.Content.ReadFromJsonAsync<JsonElement>();
        var barcodeShopB = bodyShopB.GetProperty("barcode").GetString()!;

        Assert.Equal("IB-000001", barcodeShopA);
        Assert.Equal("IB-000001", barcodeShopB);
    }

    [Fact]
    public async Task GenerateItemBarcode_ConcurrentRequests_ForSameShopReturnSequentialUniqueCodes()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcodeTasks = Enumerable
            .Range(0, 8)
            .Select(_ => GenerateItemBarcodeAsync(client, ownerToken))
            .ToArray();

        var barcodes = await Task.WhenAll(barcodeTasks);

        Assert.Equal(8, barcodes.Length);
        Assert.All(barcodes, barcode => Assert.Matches(@"^IB-\d{6}$", barcode));
        Assert.Equal(8, barcodes.Distinct().Count());

        var sequenceNumbers = barcodes
            .Select(barcode => int.Parse(barcode["IB-".Length..], CultureInfo.InvariantCulture))
            .OrderBy(value => value)
            .ToArray();

        Assert.Equal(8, sequenceNumbers.Length);
        for (var i = 0; i < sequenceNumbers.Length; i++)
        {
            Assert.Equal(i + 1, sequenceNumbers[i]);
        }
    }

    [Fact]
    public async Task PrintBarcodeLabels_AsOwner_ReturnsPdf()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var itemId = await AddItemAsync(client, ownerToken, $"Label Item {Guid.NewGuid():N}", $"LBL-{Guid.NewGuid():N}", isActive: true);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var item = await db.Items.SingleAsync(x => x.Id == itemId);
            await SeedInventoryAsync(
                db,
                item.ShopId,
                item.Id,
                item.CreatedBy,
                quantity: 5m,
                reorderLevel: 1m,
                new CatalogBatchSeed("LBL-B1", 5m, 75m, 100m, 90m, DateTimeOffset.UtcNow));
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items/barcodes/labels");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            items = new[]
            {
                new
                {
                    itemId,
                    quantity = 2,
                    inventoryBatchId = (Guid?)null,
                },
            },
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        var content = await response.Content.ReadAsByteArrayAsync();
        Assert.NotEmpty(content);
        Assert.True(content.AsSpan(0, Math.Min(content.Length, 5)).SequenceEqual("%PDF-"u8));
    }

    [Fact]
    public async Task PrintBarcodeLabels_AsStaff_ReturnsForbidden()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var (shopId, ownerToken) = await CreateShopAsyncWithId(client, token);
        var (_, staffEmail, staffPassword) = await AddUserAsync(client, ownerToken, shopId, "Staff");
        var staffToken = await LoginAsync(client, staffEmail, staffPassword);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items/barcodes/labels");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        request.Content = JsonContent.Create(new
        {
            items = new[]
            {
                new
                {
                    itemId = Guid.NewGuid(),
                    quantity = 1,
                    inventoryBatchId = (Guid?)null,
                },
            },
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PrintBarcodeLabels_WhenItemFromAnotherShop_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var (email, token) = await RegisterWithEmailAsync(client);
        var (_, ownerTokenShopA) = await CreateShopAsyncWithId(client, token);
        // Shop B belongs to a second device: one session is scoped to one shop, so a token for A
        // and a token for B cannot come from the same sign-in.
        var (_, ownerTokenShopB) = await CreateShopAsyncWithId(client, await SignInAsync(client, email));
        var itemIdFromShopA = await AddItemAsync(
            client,
            ownerTokenShopA,
            $"Cross Shop Item {Guid.NewGuid():N}",
            $"XSHOP-{Guid.NewGuid():N}",
            isActive: true);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items/barcodes/labels");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerTokenShopB);
        request.Content = JsonContent.Create(new
        {
            items = new[]
            {
                new
                {
                    itemId = itemIdFromShopA,
                    quantity = 1,
                    inventoryBatchId = (Guid?)null,
                },
            },
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Item.BarcodeLabelItemNotFound", body.GetProperty("title").GetString());
    }
}
