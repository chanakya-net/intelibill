using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class ShopTallySettingsIntegrationTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private const string Password = "Pass123!Aa";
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

    private ApplicationDbContext CreateDbContext() => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_factory.MigratorConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options);

    private static async Task<(Guid ShopId, string Token, string Email)> CreateShopAsync(HttpClient client, string prefix)
    {
        var email = $"tally-{prefix}-{Guid.NewGuid():N}@fixture.test";
        using var enrolled = await client.EnrollAsync(new
        {
            email,
            password = Password,
            firstName = "Asha",
            lastName = "Rao",
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
        });
        enrolled.EnsureSuccessStatusCode();
        var auth = await enrolled.Content.ReadFromJsonAsync<JsonElement>();

        using var createShop = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        createShop.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("accessToken").GetString());
        createShop.Content = JsonContent.Create(new
        {
            name = $"Shop {prefix}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
        });
        using var created = await client.SendAsync(createShop);
        created.EnsureSuccessStatusCode();
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("activeShopId").GetGuid(), body.GetProperty("accessToken").GetString()!, email);
    }

    [Fact]
    public async Task GetAndPut_OwnerReadsDefaultsSavesBumpsVersionAndDetectsConflict()
    {
        using var client = CreateClient();
        var (shopId, token, _) = await CreateShopAsync(client, "owner");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var initial = await client.GetAsync($"/api/shops/{shopId}/tally-settings");
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        var initialDto = await initial.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(shopId, initialDto.GetProperty("shopId").GetGuid());
        Assert.Equal(JsonValueKind.Null, initialDto.GetProperty("companyName").ValueKind);
        Assert.Equal(0, initialDto.GetProperty("version").GetInt32());

        using var firstPut = await client.PutAsJsonAsync(
            $"/api/shops/{shopId}/tally-settings",
            new { companyName = "  Green Mart Retail  ", expectedVersion = 0 });
        Assert.Equal(HttpStatusCode.OK, firstPut.StatusCode);
        var saved = await firstPut.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Green Mart Retail", saved.GetProperty("companyName").GetString());
        Assert.Equal(1, saved.GetProperty("version").GetInt32());

        using var stalePut = await client.PutAsJsonAsync(
            $"/api/shops/{shopId}/tally-settings",
            new { companyName = "Stale Write", expectedVersion = 0 });
        Assert.Equal(HttpStatusCode.Conflict, stalePut.StatusCode);
        var conflict = await stalePut.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("TallySettings.VersionConflict", conflict.GetProperty("title").GetString());

        using var clearPut = await client.PutAsJsonAsync(
            $"/api/shops/{shopId}/tally-settings",
            new { companyName = "   ", expectedVersion = 1 });
        Assert.Equal(HttpStatusCode.OK, clearPut.StatusCode);
        var cleared = await clearPut.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("companyName").ValueKind);
        Assert.Equal(2, cleared.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task Put_InvalidCompanyName_ReturnsBadRequestValidationProblem()
    {
        using var client = CreateClient();
        var (shopId, token, _) = await CreateShopAsync(client, "validation");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var tooLong = await client.PutAsJsonAsync(
            $"/api/shops/{shopId}/tally-settings",
            new { companyName = new string('X', 101), expectedVersion = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        var tooLongBody = await tooLong.Content.ReadAsStringAsync();
        Assert.Contains("at most 100 characters", tooLongBody, StringComparison.Ordinal);

        using var controlChar = await client.PutAsJsonAsync(
            $"/api/shops/{shopId}/tally-settings",
            new { companyName = "Green\nMart", expectedVersion = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, controlChar.StatusCode);
        var controlBody = await controlChar.Content.ReadAsStringAsync();
        Assert.Contains("control characters", controlBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Manager_CanReadButCannotUpdate()
    {
        using var client = CreateClient();
        var (shopId, _, email) = await CreateShopAsync(client, "manager");

        await using var db = CreateDbContext();
        var membership = await db.ShopMemberships.SingleAsync(m => m.ShopId == shopId);
        membership.ChangeAuthority(ShopRole.Manager, MembershipStatus.Active);
        await db.SaveChangesAsync();

        using var login = await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = Password });
        login.EnsureSuccessStatusCode();
        var managerToken = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;

        using var managerGet = new HttpRequestMessage(HttpMethod.Get, $"/api/shops/{shopId}/tally-settings");
        managerGet.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        using var getResponse = await client.SendAsync(managerGet);
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);

        using var managerPut = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{shopId}/tally-settings");
        managerPut.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        managerPut.Content = JsonContent.Create(new { companyName = "Blocked", expectedVersion = 0 });
        using var putResponse = await client.SendAsync(managerPut);
        Assert.Equal(HttpStatusCode.Forbidden, putResponse.StatusCode);
    }

    [Fact]
    public async Task TallyExport_UsesSavedCompanyNameInSvCurrentCompanyAndOmitsWhenCleared()
    {
        using var client = CreateClient();
        var (shopId, token, _) = await CreateShopAsync(client, "export-company");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var today = BusinessDates.Today;
        var exportUrl = $"/api/exports/sales?format=tallyXml&level=summary&startDate={today.AddDays(-1):yyyy-MM-dd}&endDate={today:yyyy-MM-dd}";

        using var blankResponse = await client.GetAsync(exportUrl);
        Assert.Equal(HttpStatusCode.OK, blankResponse.StatusCode);
        var blankPackage = TallyImportXml.ReadPackage(await blankResponse.Content.ReadAsByteArrayAsync());
        Assert.Empty(blankPackage.Masters.Descendants("SVCURRENTCOMPANY"));
        Assert.Empty(blankPackage.Vouchers.Descendants("SVCURRENTCOMPANY"));

        using var put = await client.PutAsJsonAsync(
            $"/api/shops/{shopId}/tally-settings",
            new { companyName = "Intelibill QA", expectedVersion = 0 });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        using var configuredResponse = await client.GetAsync(exportUrl);
        Assert.Equal(HttpStatusCode.OK, configuredResponse.StatusCode);
        var configuredPackage = TallyImportXml.ReadPackage(await configuredResponse.Content.ReadAsByteArrayAsync());
        Assert.Equal("Intelibill QA", configuredPackage.Masters.Descendants("SVCURRENTCOMPANY").Single().Value);
        Assert.Equal("Intelibill QA", configuredPackage.Vouchers.Descendants("SVCURRENTCOMPANY").Single().Value);
    }
}
