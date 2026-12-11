using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class PurchaseOrderDraftAndQueryTests(PostgreSqlTestFixture fixture) : PurchaseOrdersControllerTestBase(fixture)
{
    [Fact]
    public async Task CreatePurchaseOrderDraft_AsOwner_ReturnsGeneratedPoNumberAndDraftStatus()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var body = await CreateDraftAsync(client, ownerToken, "Owner");

        Assert.Equal("Draft", body.GetProperty("status").GetString());
        Assert.Matches(@"^PO-\d{4}-\d{6}$", body.GetProperty("purchaseOrderNumber").GetString()!);
        Assert.Equal("Draft for Owner", body.GetProperty("notes").GetString());
        Assert.Equal(350m, body.GetProperty("expectedTotal").GetDecimal());
        Assert.Equal(2, body.GetProperty("lines").GetArrayLength());
        Assert.Equal("Item A", body.GetProperty("lines")[0].GetProperty("description").GetString());
    }

    [Fact]
    public async Task CreatePurchaseOrderDraft_PersistsSupplierMetadata()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var body = await CreateDraftAsync(client, ownerToken, "Owner", "Acme Traders", "SUP-REF-001");

        var purchaseOrderId = body.GetProperty("purchaseOrderId").GetGuid();
        using var listRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/purchase-orders?search={Uri.EscapeDataString("Acme")}");
        listRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var listResponse = await client.SendAsync(listRequest);
        listResponse.EnsureSuccessStatusCode();
        var listBody = await listResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(1, listBody.GetProperty("totalCount").GetInt32());
        var item = Assert.Single(listBody.GetProperty("items").EnumerateArray());
        Assert.Equal(purchaseOrderId, item.GetProperty("purchaseOrderId").GetGuid());
        Assert.Equal("Acme Traders", item.GetProperty("supplierName").GetString());
        Assert.Equal("SUP-REF-001", item.GetProperty("supplierReference").GetString());
    }

    [Fact]
    public async Task CreatePurchaseOrderDraft_AsStaff_ReturnsForbidden()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var itemId = await CreateItemAsync(client, ownerToken, "Staff Attempt Item");

        var ownerShopId = await GetShopIdFromTokenAsync(client, ownerToken);
        var (staffEmail, staffPassword) = await AddStaffAsync(client, ownerToken, ownerShopId);
        var staffToken = await LoginAsync(client, staffEmail, staffPassword);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/purchase-orders");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        request.Content = JsonContent.Create(new
        {
            notes = "Staff attempt",
            lines = new[] { new { itemId, description = "Item", expectedQuantity = 1, unitCost = 10m } },
        });

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ListPurchaseOrders_OnlyReturnsActiveShopData()
    {
        using var client = CreateClient();
        var ownerTokenA = await CreateShopAsync(client, await RegisterAsync(client));
        var draftA = await CreateDraftAsync(client, ownerTokenA, "ShopA");
        var poAId = draftA.GetProperty("purchaseOrderId").GetGuid();

        var ownerTokenB = await CreateShopAsync(client, await RegisterAsync(client));
        var draftB = await CreateDraftAsync(client, ownerTokenB, "ShopB");
        var poBId = draftB.GetProperty("purchaseOrderId").GetGuid();

        using var listRequest = new HttpRequestMessage(HttpMethod.Get, "/api/purchase-orders");
        listRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerTokenA);
        var listResponse = await client.SendAsync(listRequest);
        listResponse.EnsureSuccessStatusCode();
        var list = await listResponse.Content.ReadFromJsonAsync<JsonElement>();

        var ids = list.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("purchaseOrderId").GetGuid())
            .ToArray();
        Assert.Contains(poAId, ids);
        Assert.DoesNotContain(poBId, ids);
    }

    [Fact]
    public async Task ListPurchaseOrders_SupportsSearchStatusDateAndNormalizedPagination()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));

        var alphaDraft = await CreateDraftAsync(client, ownerToken, "Alpha Rice");
        await CreateDraftAsync(client, ownerToken, "Beta Oil");

        var createdAt = alphaDraft.GetProperty("createdAt").GetDateTimeOffset();
        var orderDate = BusinessDates.Of(createdAt);
        var poNumber = alphaDraft.GetProperty("purchaseOrderNumber").GetString()!;

        using var poNumberRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/purchase-orders?search={Uri.EscapeDataString(poNumber)}&status=Draft&page=0&page_size=999");
        poNumberRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var poNumberResponse = await client.SendAsync(poNumberRequest);
        poNumberResponse.EnsureSuccessStatusCode();
        var poNumberBody = await poNumberResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(1, poNumberBody.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, poNumberBody.GetProperty("pageNumber").GetInt32());
        Assert.Equal(100, poNumberBody.GetProperty("pageSize").GetInt32());
        Assert.Equal(1, poNumberBody.GetProperty("items").GetArrayLength());

        using var lineSearchRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/purchase-orders?search={Uri.EscapeDataString("Item A")}&order_date_from={orderDate:yyyy-MM-dd}&" +
            $"order_date_to={orderDate:yyyy-MM-dd}");
        lineSearchRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var lineSearchResponse = await client.SendAsync(lineSearchRequest);
        lineSearchResponse.EnsureSuccessStatusCode();
        var lineSearchBody = await lineSearchResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(2, lineSearchBody.GetProperty("totalCount").GetInt32());
        Assert.Equal(20, lineSearchBody.GetProperty("pageSize").GetInt32());
        Assert.All(
            lineSearchBody.GetProperty("items").EnumerateArray(),
            item => Assert.Equal("Draft", item.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task ListPurchaseOrders_SearchesSupplierFieldsCreatedViaApiFlow()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));

        var matchingDraft = await CreateDraftAsync(
            client,
            ownerToken,
            "Alpha Rice",
            "Acme Traders",
            "SUP-REF-001");
        var matchingId = matchingDraft.GetProperty("purchaseOrderId").GetGuid();
        var nonMatchingDraft = await CreateDraftAsync(
            client,
            ownerToken,
            "Beta Oil",
            "Bravo Foods",
            "SUP-REF-999");
        var nonMatchingId = nonMatchingDraft.GetProperty("purchaseOrderId").GetGuid();

        using var supplierNameRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/purchase-orders?search={Uri.EscapeDataString("Acme")}");
        supplierNameRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var supplierNameResponse = await client.SendAsync(supplierNameRequest);
        supplierNameResponse.EnsureSuccessStatusCode();
        var supplierNameBody = await supplierNameResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(1, supplierNameBody.GetProperty("totalCount").GetInt32());
        var supplierNameItem = Assert.Single(supplierNameBody.GetProperty("items").EnumerateArray());
        Assert.Equal(matchingId, supplierNameItem.GetProperty("purchaseOrderId").GetGuid());
        Assert.Equal("Acme Traders", supplierNameItem.GetProperty("supplierName").GetString());
        Assert.Equal("SUP-REF-001", supplierNameItem.GetProperty("supplierReference").GetString());
        Assert.Equal(0, supplierNameItem.GetProperty("receivedQuantity").GetInt32());

        using var supplierReferenceRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/purchase-orders?search={Uri.EscapeDataString("SUP-REF-001")}");
        supplierReferenceRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var supplierReferenceResponse = await client.SendAsync(supplierReferenceRequest);
        supplierReferenceResponse.EnsureSuccessStatusCode();
        var supplierReferenceBody = await supplierReferenceResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(1, supplierReferenceBody.GetProperty("totalCount").GetInt32());
        var supplierReferenceItem = Assert.Single(supplierReferenceBody.GetProperty("items").EnumerateArray());
        Assert.Equal(matchingId, supplierReferenceItem.GetProperty("purchaseOrderId").GetGuid());
        Assert.DoesNotContain(
            supplierReferenceBody.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("purchaseOrderId").GetGuid()),
            id => id == nonMatchingId);
    }

    [Fact]
    public async Task GetPurchaseOrderDetail_ForOtherShopReturnsNotFound()
    {
        using var client = CreateClient();
        var ownerTokenA = await CreateShopAsync(client, await RegisterAsync(client));
        var draftA = await CreateDraftAsync(client, ownerTokenA, "ShopA");
        var poAId = draftA.GetProperty("purchaseOrderId").GetGuid();

        var ownerTokenB = await CreateShopAsync(client, await RegisterAsync(client));

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/purchase-orders/{poAId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerTokenB);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PurchaseOrderMutations_ForOtherActiveShopReturnNotFoundAndDoNotMutateSourceShopData()
    {
        using var client = CreateClient();
        var ownerTokenA = await CreateShopAsync(client, await RegisterAsync(client));
        var supplierIdA = await CreateSupplierAsync(client, ownerTokenA, "Isolation Supplier A");
        var draftForUpdate = await CreateDraftWithSupplierAsync(client, ownerTokenA, supplierIdA, "IsoUpdate");
        var draftForDelete = await CreateDraftWithSupplierAsync(client, ownerTokenA, supplierIdA, "IsoDelete");
        var placedForCancel = await CreatePlacedSingleLinePoAsync(client, ownerTokenA, supplierIdA, "IsoCancel");
        var placedForReceive = await CreatePlacedSingleLinePoAsync(client, ownerTokenA, supplierIdA, "IsoReceive");
        var partialForClose = await CreatePlacedSingleLinePoAsync(client, ownerTokenA, supplierIdA, "IsoClose", expectedQuantity: 2);

        using (var receiveRequest = CreateReceiveRequest(
            ownerTokenA,
            partialForClose.PurchaseOrderId,
            partialForClose.LineId,
            $"B-{Guid.NewGuid():N}",
            quantity: 1))
        {
            (await client.SendAsync(receiveRequest)).EnsureSuccessStatusCode();
        }

        var ownerTokenB = await CreateShopAsync(client, await RegisterAsync(client));
        var otherShopItemId = await CreateItemAsync(client, ownerTokenB, "Other shop replacement item");

        var updatePoId = draftForUpdate.GetProperty("purchaseOrderId").GetGuid();
        using var updateRequest = new HttpRequestMessage(HttpMethod.Put, $"/api/purchase-orders/{updatePoId}");
        updateRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerTokenB);
        updateRequest.Content = JsonContent.Create(new
        {
            lines = new[] { new { itemId = otherShopItemId, description = "Other shop item", expectedQuantity = 1, unitCost = 1m } },
        });

        using var placeRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/purchase-orders/{draftForUpdate.GetProperty("purchaseOrderId").GetGuid()}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerTokenB);

        using var deleteRequest = new HttpRequestMessage(
            HttpMethod.Delete,
            $"/api/purchase-orders/{draftForDelete.GetProperty("purchaseOrderId").GetGuid()}");
        deleteRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerTokenB);

        using var cancelRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{placedForCancel.PurchaseOrderId}/cancel");
        cancelRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerTokenB);
        cancelRequest.Content = JsonContent.Create(new { reason = "Other shop cancel" });

        using var closeRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{partialForClose.PurchaseOrderId}/close");
        closeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerTokenB);
        closeRequest.Content = JsonContent.Create(new { reason = "Other shop close" });

        using var receiveRequestB = CreateReceiveRequest(
            ownerTokenB,
            placedForReceive.PurchaseOrderId,
            placedForReceive.LineId,
            $"B-{Guid.NewGuid():N}");

        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(updateRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(placeRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(deleteRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(cancelRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(receiveRequestB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(closeRequest)).StatusCode);

        await VerifyForeignOrderIsolationAsync(draftForDelete, placedForCancel, placedForReceive, partialForClose, updatePoId);
    }

    private async Task VerifyForeignOrderIsolationAsync(
        JsonElement draftForDelete,
        (Guid PurchaseOrderId, Guid LineId) placedForCancel,
        (Guid PurchaseOrderId, Guid LineId) placedForReceive,
        (Guid PurchaseOrderId, Guid LineId) partialForClose,
        Guid updatePoId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(PurchaseOrderStatus.Draft, (await db.PurchaseOrders.SingleAsync(p => p.Id == updatePoId)).Status);
        Assert.Equal(
            PurchaseOrderStatus.Draft,
            (await db.PurchaseOrders.SingleAsync(p => p.Id == draftForDelete.GetProperty("purchaseOrderId").GetGuid())).Status);
        Assert.Equal(
            PurchaseOrderStatus.Placed,
            (await db.PurchaseOrders.SingleAsync(p => p.Id == placedForCancel.PurchaseOrderId)).Status);
        Assert.Equal(
            PurchaseOrderStatus.Placed,
            (await db.PurchaseOrders.SingleAsync(p => p.Id == placedForReceive.PurchaseOrderId)).Status);
        Assert.Equal(
            PurchaseOrderStatus.PartiallyReceived,
            (await db.PurchaseOrders.SingleAsync(p => p.Id == partialForClose.PurchaseOrderId)).Status);
        Assert.Equal(1, await db.PurchaseOrderReceipts.CountAsync(r => r.PurchaseOrderId == partialForClose.PurchaseOrderId));
    }

    [Fact]
    public async Task CreatePurchaseOrderDraft_GeneratesSequencePerShopAndYear()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));

        var first = await CreateDraftAsync(client, ownerToken, "First");
        var second = await CreateDraftAsync(client, ownerToken, "Second");

        var firstNumber = first.GetProperty("purchaseOrderNumber").GetString()!;
        var secondNumber = second.GetProperty("purchaseOrderNumber").GetString()!;

        Assert.NotEqual(firstNumber, secondNumber);
        Assert.Matches(@"^PO-\d{4}-000001$", firstNumber);
        Assert.Matches(@"^PO-\d{4}-\d{6}$", firstNumber);
        Assert.Matches(@"^PO-\d{4}-000002$", secondNumber);
    }

    [Fact]
    public async Task CreatePurchaseOrderDraft_ConcurrentCreates_ReturnsUniquePoNumbersWithoutFailures()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        // Run 5 concurrent creates
        var tasks = Enumerable.Range(1, 5).Select(i => Task.Run(async () =>
        {
            using var localClient = CreateClient();
            return await CreateDraftAsync(localClient, ownerToken, $"Concurrent-{i}");
        })).ToArray();

        var results = await Task.WhenAll(tasks);

        var poNumbers = results.Select(r => r.GetProperty("purchaseOrderNumber").GetString()!).ToArray();

        // Assert all PO numbers are unique
        Assert.Equal(5, poNumbers.Distinct().Count());

        // Assert they follow the expected pattern
        foreach (var num in poNumbers)
        {
            Assert.Matches(@"^PO-\d{4}-\d{6}$", num);
        }
    }

    [Fact]
    public async Task UpdatePurchaseOrderDraft_WhenPlaced_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Active Supplier 3");
        var draft = await CreateDraftWithSupplierAsync(client, ownerToken, supplierId, "EditBlocked");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();

        using var placeRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        await (await client.SendAsync(placeRequest)).EnsureSuccessStatusCode().Content.ReadAsStringAsync();

        using var updateRequest = new HttpRequestMessage(
            HttpMethod.Put, $"/api/purchase-orders/{poId}");
        updateRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        updateRequest.Content = JsonContent.Create(new
        {
            lines = new[] { new { description = "Item A", expectedQuantity = 5, unitCost = 200m } },
        });

        var updateResponse = await client.SendAsync(updateRequest);
        Assert.Equal(HttpStatusCode.BadRequest, updateResponse.StatusCode);
    }

    [Fact]
    public async Task DeletePurchaseOrderDraft_AsOwner_ReturnsNoContent()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var draft = await CreateDraftAsync(client, ownerToken, "DeleteMe");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();

        using var deleteRequest = new HttpRequestMessage(
            HttpMethod.Delete, $"/api/purchase-orders/{poId}");
        deleteRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var deleteResponse = await client.SendAsync(deleteRequest);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
    }

    [Fact]
    public async Task DeletePurchaseOrderDraft_WhenPlaced_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Active Supplier 4");
        var draft = await CreateDraftWithSupplierAsync(client, ownerToken, supplierId, "PlacedDelete");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();

        using var placeRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        (await client.SendAsync(placeRequest)).EnsureSuccessStatusCode();

        using var deleteRequest = new HttpRequestMessage(
            HttpMethod.Delete, $"/api/purchase-orders/{poId}");
        deleteRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var deleteResponse = await client.SendAsync(deleteRequest);
        Assert.Equal(HttpStatusCode.BadRequest, deleteResponse.StatusCode);
    }

    [Fact]
    public async Task ListPurchaseOrders_StaffCanView()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        await CreateDraftAsync(client, ownerToken, "ForStaffView");

        var ownerShopId = await GetShopIdFromTokenAsync(client, ownerToken);
        var (staffEmail, staffPassword) = await AddStaffAsync(client, ownerToken, ownerShopId);
        var staffToken = await LoginAsync(client, staffEmail, staffPassword);

        using var listRequest = new HttpRequestMessage(HttpMethod.Get, "/api/purchase-orders");
        listRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        var listResponse = await client.SendAsync(listRequest);

        listResponse.EnsureSuccessStatusCode();
        var body = await listResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("totalCount").GetInt32() >= 1);
    }
}
