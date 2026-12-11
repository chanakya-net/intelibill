using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
/// <summary>
/// What the boundary is for: a query or a write that forgets its own
/// <c>shop_id</c> predicate must come back empty or be refused, rather than
/// reaching another merchant's stock, sales, ledgers or money. Every
/// assertion here runs as the restricted runtime role with a real shop
/// context, and the before/after state is read through the owner identity so
/// a denied write is proved to have changed nothing.
/// </summary>
[Collection("Integration Tests")]
public sealed partial class TenantRowLevelSecurityTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
#pragma warning restore CA1506
{
    private const string SharedPassword = "Pass123!Aa";

    private readonly ApiWebApplicationFactory _factory = new(fixture);

    public ValueTask InitializeAsync() => _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    });

    private static string UniquePhone() => $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}";

    internal static async Task<(Guid ShopId, string AccessToken)> CreateShopWithTokenAsync(HttpClient client, string prefix)
    {
        var enrolled = await client.EnrollAsync(new
        {
            email = $"rls-tenant-{prefix}-{Guid.NewGuid():N}@test.com",
            password = SharedPassword,
            firstName = "Verified",
            lastName = "Account",
            phoneNumber = UniquePhone(),
        });
        enrolled.EnsureSuccessStatusCode();
        var account = await enrolled.Content.ReadFromJsonAsync<JsonElement>();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.GetProperty("accessToken").GetString());
        request.Content = JsonContent.Create(new
        {
            name = $"Tenant {prefix} {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
        });
        var created = await client.SendAsync(request);
        created.EnsureSuccessStatusCode();
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();

        return (body.GetProperty("activeShopId").GetGuid(), body.GetProperty("accessToken").GetString()!);
    }

    internal static async Task<Guid> CreateItemAsync(HttpClient client, string token, string name)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name,
            barcode = $"ITM-{Guid.NewGuid():N}",
            description = "Isolation fixture",
            uom = "kg",
            isActive = true,
            hsnCode = "10063090",
            defaultTaxRatePercent = 5m,
        });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreatePurchaseOrderAsync(HttpClient client, string token)
    {
        var firstItem = await CreateItemAsync(client, token, "PO Item A");
        var secondItem = await CreateItemAsync(client, token, "PO Item B");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/purchase-orders");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            notes = "Isolation fixture",
            supplierName = "Acme Traders",
            supplierReference = $"SUP-{Guid.NewGuid():N}",
            lines = new[]
            {
                new { itemId = firstItem, description = "Item A", expectedQuantity = 3, unitCost = 100m },
                new { itemId = secondItem, description = "Item B", expectedQuantity = 2, unitCost = 25m },
            },
        });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("purchaseOrderId").GetGuid();
    }

    /// <summary>Opens a runtime-role connection scoped to one shop, as a request would be.</summary>
    private async Task<NpgsqlConnection> OpenScopedAsync(Guid shopId)
    {
        var connection = new NpgsqlConnection(_factory.RuntimeConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            select set_config('app.current_user_id', @user_id, false);
            select set_config('app.active_shop_id', @shop_id, false);
            """;
        command.Parameters.AddWithValue("user_id", Guid.NewGuid().ToString());
        command.Parameters.AddWithValue("shop_id", shopId.ToString());
        await command.ExecuteNonQueryAsync();

        return connection;
    }

    private async Task<T> ReadAsOwnerAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(_factory.MigratorConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync())!;
    }
}
