using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class InventoryAdjustmentControllerTests
{
    private static string UniqueEmail() => $"adjustment-{Guid.NewGuid():N}@test.com";

    private static string UniquePhone() => $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}";

    private static async Task<string> RegisterAsync(HttpClient client)
    {
        var response = await client.EnrollAsync(new
        {
            email = UniqueEmail(),
            password = "Pass123!Aa",
            firstName = "Test",
            lastName = "User",
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}"
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private static async Task<(Guid ShopId, string AccessToken)> CreateShopAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name = $"Shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("activeShopId").GetGuid(), body.GetProperty("accessToken").GetString()!);
    }

    private static async Task<(Guid ItemId, Guid BatchId)> CreateInboundAsync(
        HttpClient client,
        string token,
        decimal quantity,
        decimal costPrice)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            itemName = $"Adjustment Item {Guid.NewGuid():N}",
            barcode = $"ADJ-{Guid.NewGuid():N}",
            itemDescription = "Adjustment test item",
            uom = "kg",
            batchNumber = $"B-{Guid.NewGuid():N}"[..18],
            quantity,
            totalPurchaseCost = costPrice * quantity,
            mrp = 120m,
            salesPrice = 110m,
            taxRatePercent = 5m,
            taxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId = (Guid?)null,
            referenceNumber = "PO-ADJ",
            notes = "Initial inbound",
            performedAt = (DateTimeOffset?)null,
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("itemId").GetGuid(), body.GetProperty("inventoryBatchId").GetGuid());
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task<(Guid AdjustmentId, string AdjustmentNumber)> CreateAdjustmentAsync(
        HttpClient client,
        string token,
        Guid batchId,
        InventoryAdjustmentDirection direction,
        InventoryAdjustmentReason reason,
        decimal quantity,
        string notes)
#pragma warning restore IB1004
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/batches/{batchId}/adjust");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            direction,
            reason,
            quantity,
            performedAt = (DateTimeOffset?)null,
            notes,
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("adjustmentId").GetGuid(), body.GetProperty("adjustmentNumber").GetString()!);
    }

    private static async Task<string> AddUserAndLoginAsync(
        HttpClient client,
        string ownerToken,
        Guid shopId,
        string role)
    {
        var email = UniqueEmail();
        const string password = "StaffPass1!";

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            shopIds = new[] { shopId },
            email,
            firstName = role,
            lastName = "Member",
            phoneNumber = UniquePhone(),
            password,
            confirmPassword = password,
            role,
        });
        using var response = await client.SeedVerifiedStaffAsync(request);
        response.EnsureSuccessStatusCode();

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new
        {
            identifier = email,
            password,
        });
        loginResponse.EnsureSuccessStatusCode();
        var loginBody = await loginResponse.Content.ReadFromJsonAsync<JsonElement>();
        return loginBody.GetProperty("accessToken").GetString()!;
    }

    private static async Task SeedSimpleAdjustmentAsync(ApplicationDbContext db, Guid shopId)
    {
        var performer = User.CreateWithEmail($"history-simple-{Guid.NewGuid():N}@test.com", "hash", "History", "Viewer");
        db.Users.Add(performer);
        var item = Item.Create(shopId, $"Simple Item {Guid.NewGuid():N}", null, "kg", $"SIMPLE-{Guid.NewGuid():N}", true, performer.Id);
        var batch = InventoryBatch.Create(
            shopId,
            item.Id,
            $"SB-{Guid.NewGuid():N}"[..18],
            10m,
            30m,
            50m,
            45m,
            5m,
            false,
            null,
            null,
            null,
            performer.Id).Value;
        var adjustment = CreateAdjustmentForTest(
            shopId,
            item.Id,
            batch.Id,
            performer.Id,
            $"ADJ-SIMPLE-{Guid.NewGuid():N}"[..24],
            InventoryAdjustmentDirection.Decrease,
            InventoryAdjustmentReason.Damaged,
            1m,
            30m,
            new DateTimeOffset(2026, 5, 1, 9, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 5, 1, 9, 1, 0, TimeSpan.Zero),
            null);

        db.Items.Add(item);
        db.InventoryBatches.Add(batch);
        db.InventoryAdjustments.Add(adjustment);
        await db.SaveChangesAsync();
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static InventoryAdjustment CreateAdjustmentForTest(
        Guid shopId,
        Guid itemId,
        Guid batchId,
        Guid performedBy,
        string adjustmentNumber,
        InventoryAdjustmentDirection direction,
        InventoryAdjustmentReason reason,
        decimal quantity,
        decimal unitCost,
        DateTimeOffset performedAt,
        DateTimeOffset createdAt,
        string? notes)
#pragma warning restore IB1004
    {
        const decimal quantityBefore = 10m;
        var quantityAfter = direction == InventoryAdjustmentDirection.Increase
            ? quantityBefore + quantity
            : quantityBefore - quantity;
        var adjustment = InventoryAdjustment.Create(
            shopId,
            itemId,
            batchId,
            adjustmentNumber,
            direction,
            reason,
            quantity,
            unitCost,
            decimal.Round(quantity * unitCost, 2, MidpointRounding.AwayFromZero),
            quantityBefore,
            quantityAfter,
            quantityBefore,
            quantityAfter,
            performedAt,
            performedBy,
            notes,
            performedBy).Value;

        typeof(BaseEntity).GetProperty(nameof(BaseEntity.CreatedAt))!.SetValue(adjustment, createdAt);
        return adjustment;
    }
}
