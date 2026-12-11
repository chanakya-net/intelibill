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
public sealed class PurchaseOrderLifecycleTests(PostgreSqlTestFixture fixture) : PurchaseOrdersControllerTestBase(fixture)
{
    [Fact]
    public async Task ClosePurchaseOrder_WhenPartiallyReceived_RecordsAuditAndClosedStatus()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Close Supplier");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, ownerToken, supplierId, "Close", expectedQuantity: 2);

        using var receiveRequest = CreateReceiveRequest(ownerToken, poId, lineId, $"B-{Guid.NewGuid():N}", quantity: 1);
        (await client.SendAsync(receiveRequest)).EnsureSuccessStatusCode();

        using var closeRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{poId}/close");
        closeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        closeRequest.Content = JsonContent.Create(new { reason = "Supplier short shipped" });

        var closeResponse = await client.SendAsync(closeRequest);

        closeResponse.EnsureSuccessStatusCode();
        var body = await closeResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Closed", body.GetProperty("status").GetString());
        Assert.Equal("Supplier short shipped", body.GetProperty("closeReason").GetString());
#pragma warning disable xUnit2024 // Keep the original assertion and its failure diagnostics.
        Assert.True(body.GetProperty("closedAt").ValueKind == JsonValueKind.String);
#pragma warning restore xUnit2024

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var po = await db.PurchaseOrders.SingleAsync(p => p.Id == poId);
        Assert.Equal(Intelibill.Domain.Enums.PurchaseOrderStatus.Closed, po.Status);
        Assert.Equal("Supplier short shipped", po.CloseReason);
        Assert.NotNull(po.ClosedAt);
        Assert.NotNull(po.ClosedBy);
    }

    [Fact]
    public async Task ClosePurchaseOrder_WhenPlaced_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Close Invalid Supplier");
        var (poId, _) = await CreatePlacedSingleLinePoAsync(client, ownerToken, supplierId, "CloseInvalid");

        using var closeRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{poId}/close");
        closeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        closeRequest.Content = JsonContent.Create(new { reason = "No stock" });

        var closeResponse = await client.SendAsync(closeRequest);

        Assert.Equal(HttpStatusCode.BadRequest, closeResponse.StatusCode);
    }

    [Fact]
    public async Task PlacePurchaseOrder_AsOwner_ReturnsPlacedStatus()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Active Supplier");
        var draft = await CreateDraftWithSupplierAsync(client, ownerToken, supplierId, "Place");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();

        using var placeRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var placeResponse = await client.SendAsync(placeRequest);
        placeResponse.EnsureSuccessStatusCode();
        var body = await placeResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("Placed", body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task PlacePurchaseOrder_AsStaff_ReturnsForbidden()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Active Supplier 2");
        var draft = await CreateDraftWithSupplierAsync(client, ownerToken, supplierId, "StaffPlace");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();

        var ownerShopId = await GetShopIdFromTokenAsync(client, ownerToken);
        var (staffEmail, staffPassword) = await AddStaffAsync(client, ownerToken, ownerShopId);
        var staffToken = await LoginAsync(client, staffEmail, staffPassword);

        using var placeRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);

        var placeResponse = await client.SendAsync(placeRequest);
        Assert.Equal(HttpStatusCode.Forbidden, placeResponse.StatusCode);
    }

    [Fact]
    public async Task PurchaseOrderLifecycle_AsManager_CanCreateUpdatePlaceReceiveCloseCancelAndDeleteDrafts()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Manager Supplier");
        var (managerEmail, managerPassword) = await AddManagerAsync(client, ownerToken, shopId);
        var managerToken = await LoginAsync(client, managerEmail, managerPassword);

        var draft = await CreateDraftWithSupplierAsync(client, managerToken, supplierId, "ManagerLifecycle");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();
        var itemId = draft.GetProperty("lines")[0].GetProperty("itemId").GetGuid();

        using var updateRequest = new HttpRequestMessage(HttpMethod.Put, $"/api/purchase-orders/{poId}");
        updateRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        updateRequest.Content = JsonContent.Create(new
        {
            supplierId,
            notes = "Manager updated",
            lines = new[] { new { itemId, description = "Manager Item Updated", expectedQuantity = 2, unitCost = 15m } },
        });
        var updateResponse = await client.SendAsync(updateRequest);
        Assert.True(updateResponse.IsSuccessStatusCode, await updateResponse.Content.ReadAsStringAsync());
        var updated = await updateResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(30m, updated.GetProperty("expectedTotal").GetDecimal());
        Assert.Equal("Manager updated", updated.GetProperty("notes").GetString());

        using var placeRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{poId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        var placeResponse = await client.SendAsync(placeRequest);
        placeResponse.EnsureSuccessStatusCode();
        var placed = await placeResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Placed", placed.GetProperty("status").GetString());

        var lineId = placed.GetProperty("lines")[0].GetProperty("lineId").GetGuid();
        using var receiveRequest = CreateReceiveRequest(managerToken, poId, lineId, $"B-{Guid.NewGuid():N}", quantity: 1);
        var receiveResponse = await client.SendAsync(receiveRequest);
        receiveResponse.EnsureSuccessStatusCode();
        Assert.Equal(
            "PartiallyReceived",
            (await receiveResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        using var closeRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{poId}/close");
        closeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        closeRequest.Content = JsonContent.Create(new { reason = "Manager short close" });
        var closeResponse = await client.SendAsync(closeRequest);
        closeResponse.EnsureSuccessStatusCode();
        Assert.Equal("Closed", (await closeResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        var cancelDraft = await CreateDraftWithSupplierAsync(client, managerToken, supplierId, "ManagerCancel");
        var cancelPoId = cancelDraft.GetProperty("purchaseOrderId").GetGuid();
        using var cancelPlaceRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{cancelPoId}/place");
        cancelPlaceRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        (await client.SendAsync(cancelPlaceRequest)).EnsureSuccessStatusCode();
        using var cancelRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{cancelPoId}/cancel");
        cancelRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        cancelRequest.Content = JsonContent.Create(new { reason = "Manager cancelled" });
        var cancelResponse = await client.SendAsync(cancelRequest);
        cancelResponse.EnsureSuccessStatusCode();
        Assert.Equal("Cancelled", (await cancelResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        var deleteDraft = await CreateDraftWithSupplierAsync(client, managerToken, supplierId, "ManagerDelete");
        var deletePoId = deleteDraft.GetProperty("purchaseOrderId").GetGuid();
        using var deleteRequest = new HttpRequestMessage(HttpMethod.Delete, $"/api/purchase-orders/{deletePoId}");
        deleteRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(deleteRequest)).StatusCode);
    }

    [Fact]
    public async Task PurchaseOrderLifecycle_AsStaffCanListAndDetailButCannotMutate()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Staff Matrix Supplier");
        var draft = await CreateDraftWithSupplierAsync(client, ownerToken, supplierId, "StaffMatrixDraft");
        var draftPoId = draft.GetProperty("purchaseOrderId").GetGuid();
        var draftLineItemId = draft.GetProperty("lines")[0].GetProperty("itemId").GetGuid();
        var placed = await CreatePlacedSingleLinePoAsync(client, ownerToken, supplierId, "StaffMatrixPlaced", expectedQuantity: 2);

        var (staffEmail, staffPassword) = await AddStaffAsync(client, ownerToken, shopId);
        var staffToken = await LoginAsync(client, staffEmail, staffPassword);

        using var listRequest = new HttpRequestMessage(HttpMethod.Get, "/api/purchase-orders");
        listRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        (await client.SendAsync(listRequest)).EnsureSuccessStatusCode();

        using var detailRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/purchase-orders/{draftPoId}");
        detailRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        (await client.SendAsync(detailRequest)).EnsureSuccessStatusCode();

        using var createRequest = new HttpRequestMessage(HttpMethod.Post, "/api/purchase-orders");
        createRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        createRequest.Content = JsonContent.Create(new
        {
            supplierId,
            lines = new[] { new { itemId = draftLineItemId, description = "Staff create", expectedQuantity = 1, unitCost = 10m } },
        });

        using var updateRequest = new HttpRequestMessage(HttpMethod.Put, $"/api/purchase-orders/{draftPoId}");
        updateRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        updateRequest.Content = JsonContent.Create(new
        {
            supplierId,
            lines = new[] { new { itemId = draftLineItemId, description = "Staff update", expectedQuantity = 1, unitCost = 10m } },
        });

        using var placeRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{draftPoId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);

        using var deleteRequest = new HttpRequestMessage(HttpMethod.Delete, $"/api/purchase-orders/{draftPoId}");
        deleteRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);

        using var cancelRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{placed.PurchaseOrderId}/cancel");
        cancelRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        cancelRequest.Content = JsonContent.Create(new { reason = "Staff cancel" });

        using var receiveRequest = CreateReceiveRequest(
            staffToken,
            placed.PurchaseOrderId,
            placed.LineId,
            $"B-{Guid.NewGuid():N}",
            quantity: 1);

        using var closeRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{placed.PurchaseOrderId}/close");
        closeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        closeRequest.Content = JsonContent.Create(new { reason = "Staff close" });

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(createRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(updateRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(placeRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(deleteRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(cancelRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(receiveRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(closeRequest)).StatusCode);
    }

    [Fact]
    public async Task PlacePurchaseOrder_WithoutSupplier_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var draft = await CreateDraftAsync(client, ownerToken, "NoSupplier");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();

        using var placeRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var placeResponse = await client.SendAsync(placeRequest);
        Assert.Equal(HttpStatusCode.BadRequest, placeResponse.StatusCode);
    }

    [Fact]
    public async Task CancelPurchaseOrder_PlacedWithNoReceipts_ReturnsCancelledStatus()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Active Supplier 5");
        var draft = await CreateDraftWithSupplierAsync(client, ownerToken, supplierId, "Cancel");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();

        using var placeRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        (await client.SendAsync(placeRequest)).EnsureSuccessStatusCode();

        using var cancelRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/cancel");
        cancelRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        cancelRequest.Content = JsonContent.Create(new { reason = "Supplier unavailable" });

        var cancelResponse = await client.SendAsync(cancelRequest);
        cancelResponse.EnsureSuccessStatusCode();
        var body = await cancelResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("Cancelled", body.GetProperty("status").GetString());
        Assert.Equal("Supplier unavailable", body.GetProperty("cancellationReason").GetString());
    }

    [Fact]
    public async Task CancelPurchaseOrder_AsStaff_ReturnsForbidden()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var draft = await CreateDraftAsync(client, ownerToken, "StaffCancel");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();

        var ownerShopId = await GetShopIdFromTokenAsync(client, ownerToken);
        var (staffEmail, staffPassword) = await AddStaffAsync(client, ownerToken, ownerShopId);
        var staffToken = await LoginAsync(client, staffEmail, staffPassword);

        using var cancelRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/cancel");
        cancelRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        cancelRequest.Content = JsonContent.Create(new { reason = "attempt" });

        var cancelResponse = await client.SendAsync(cancelRequest);
        Assert.Equal(HttpStatusCode.Forbidden, cancelResponse.StatusCode);
    }

    [Fact]
    public async Task CancelPurchaseOrder_Draft_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var draft = await CreateDraftAsync(client, ownerToken, "CancelDraftAttempt");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();

        using var cancelRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/cancel");
        cancelRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        cancelRequest.Content = JsonContent.Create(new { reason = "Attempted cancel of draft" });

        var cancelResponse = await client.SendAsync(cancelRequest);
        Assert.Equal(HttpStatusCode.BadRequest, cancelResponse.StatusCode);
    }

    [Fact]
    public async Task CancelPurchaseOrder_WithBlankReason_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Active Supplier 6");
        var draft = await CreateDraftWithSupplierAsync(client, ownerToken, supplierId, "BlankReason");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();

        using var placeRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        (await client.SendAsync(placeRequest)).EnsureSuccessStatusCode();

        using var cancelRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/cancel");
        cancelRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        cancelRequest.Content = JsonContent.Create(new { reason = "   " });

        var cancelResponse = await client.SendAsync(cancelRequest);
        Assert.Equal(HttpStatusCode.BadRequest, cancelResponse.StatusCode);
    }

    [Fact]
    public async Task CancelPurchaseOrder_WithNullReason_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Active Supplier 7");
        var draft = await CreateDraftWithSupplierAsync(client, ownerToken, supplierId, "NullReason");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();

        using var placeRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        (await client.SendAsync(placeRequest)).EnsureSuccessStatusCode();

        using var cancelRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/cancel");
        cancelRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        cancelRequest.Content = JsonContent.Create(new { reason = (string?)null });

        var cancelResponse = await client.SendAsync(cancelRequest);
        Assert.Equal(HttpStatusCode.BadRequest, cancelResponse.StatusCode);
    }

    [Fact]
    public async Task CancelPurchaseOrder_WithOversizedReason_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Active Supplier 8");
        var draft = await CreateDraftWithSupplierAsync(client, ownerToken, supplierId, "LongReason");
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();

        using var placeRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        (await client.SendAsync(placeRequest)).EnsureSuccessStatusCode();

        using var cancelRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/purchase-orders/{poId}/cancel");
        cancelRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        cancelRequest.Content = JsonContent.Create(new { reason = new string('A', 501) });

        var cancelResponse = await client.SendAsync(cancelRequest);
        Assert.Equal(HttpStatusCode.BadRequest, cancelResponse.StatusCode);
    }
}
