using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Integration.Tests.Features.Hsn.HsnLookupTestApi;

namespace Intelibill.Integration.Tests.Features.Hsn;

[Collection("Integration Tests")]
public sealed class HsnLookupTests : IAsyncLifetime, IDisposable
{
    private readonly FakeHsnServiceState _hsnState;
    private readonly ApiWebApplicationFactory _factory;

    public HsnLookupTests(PostgreSqlTestFixture fixture)
    {
        _hsnState = new FakeHsnServiceState();
        _factory = CreateFactory(fixture, _hsnState);
    }

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private HttpClient CreateClient() => HsnLookupTestApi.CreateClient(_factory);

    [Fact]
    public async Task LookupHsn_Unauthenticated_Returns401()
    {
        using var client = CreateClient();

        var response = await client.PostAsJsonAsync("/api/hsn/lookup", new { productName = "Paracetamol" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task LookupHsn_CacheMiss_CallsExternalApiAndReturnsResult()
    {
        _hsnState.Responder = _ => FakeHsnServiceState.JsonOk(FakeHsnServiceState.SingleResultJson);

        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));

        using var request = AuthedPost("/api/hsn/lookup", token, new { productName = "Paracetamol" });
        var response = await client.SendAsync(request);

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var suggestion = Assert.Single(body.GetProperty("suggestions").EnumerateArray());
        Assert.Equal("30049069", suggestion.GetProperty("hsnCode").GetString());
        Assert.Equal(JsonValueKind.Number, suggestion.GetProperty("gstRate").ValueKind);
        Assert.Equal(5m, suggestion.GetProperty("gstRate").GetDecimal());

        Assert.Equal(1, _hsnState.CallCount);
    }

    [Fact]
    public async Task LookupHsn_CacheMiss_SavesResultToDatabase()
    {
        _hsnState.Responder = _ => FakeHsnServiceState.JsonOk(FakeHsnServiceState.SingleResultJson);

        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));

        using var responseRequest = AuthedPost("/api/hsn/lookup", token, new { productName = "Paracetamol" });
        using var response = await client.SendAsync(responseRequest);
        response.EnsureSuccessStatusCode();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var count = await db.HsnCaches.CountAsync();
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task LookupHsn_CacheHit_ReturnsFromDatabaseWithoutCallingApi()
    {
        _hsnState.Responder = _ => FakeHsnServiceState.JsonOk(FakeHsnServiceState.SingleResultJson);

        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));

        using var response1Request = AuthedPost("/api/hsn/lookup", token, new { productName = "Paracetamol" });
        using var response1 = await client.SendAsync(response1Request);
        response1.EnsureSuccessStatusCode();
        Assert.Equal(1, _hsnState.CallCount);

        _hsnState.Responder = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);

        using var response2Request = AuthedPost("/api/hsn/lookup", token, new { productName = "Paracetamol" });
        using var response2 = await client.SendAsync(response2Request);
        response2.EnsureSuccessStatusCode();
        Assert.Equal(1, _hsnState.CallCount);
    }

    [Fact]
    public async Task LookupHsn_EmptyProductName_Returns400()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));

        using var responseRequest = AuthedPost("/api/hsn/lookup", token, new { productName = "" });
        using var response = await client.SendAsync(responseRequest);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, _hsnState.CallCount);
    }
}
