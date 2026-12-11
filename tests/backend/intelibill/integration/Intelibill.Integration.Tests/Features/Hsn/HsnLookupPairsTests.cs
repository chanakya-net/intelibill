using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Integration.Tests.Features.Hsn.HsnLookupTestApi;

namespace Intelibill.Integration.Tests.Features.Hsn;

/// <summary>
/// The lookup's code-and-rate pairs, end to end. A class of its own, so it gets its own database from the
/// class fixture and runs beside <see cref="HsnLookupTests"/> instead of queueing behind it.
/// </summary>
[Collection("Integration Tests")]
public sealed class HsnLookupPairsTests : IAsyncLifetime, IDisposable
{
    private const string SeveralPairsJson = """
        {
          "success": true,
          "data": [
            {"hsn_number":"10063020","gst_rate":"5%"},
            {"hsn_number":"10063020","gst_rate":"0%"},
            {"hsn_number":"10063090","gst_rate":"0.25%"}
          ],
          "error": null
        }
        """;

    private const string NoMatchJson = """{"success":true,"data":[],"error":null}""";

    private const string PartlyInvalidJson = """
        {
          "success": true,
          "data": [
            {"hsn_number":"8471.30.10","gst_rate":"18%"},
            {"hsn_number":"84713010","gst_rate":"18%"},
            {"hsn_number":"84713090","gst_rate":"eighteen"}
          ],
          "error": null
        }
        """;

    private const string OldShapeJson = """
        {
          "success": true,
          "data": {"name":"Paracetamol","hsn":["30049069"],"taxScenarios":[{"condition":"Standard","taxPercentage":"5%"}]},
          "error": null
        }
        """;

    private readonly FakeHsnServiceState _hsnState = new();
    private readonly ApiWebApplicationFactory _factory;

    public HsnLookupPairsTests(PostgreSqlTestFixture fixture)
    {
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
    public async Task LookupHsn_SeveralPairs_ReturnsEveryPairInTheFinderOrder()
    {
        _hsnState.Responder = _ => FakeHsnServiceState.JsonOk(SeveralPairsJson);

        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));

        using var responseRequest = AuthedPost("/api/hsn/lookup", token, new { productName = "Basmati rice" });
        using var response = await client.SendAsync(responseRequest);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            ["10063020 5", "10063020 0", "10063090 0.25"],
            DescribeSuggestions(body));
    }

    [Fact]
    public async Task LookupHsn_SeveralPairs_AreReadBackFromTheCacheInTheSameOrder()
    {
        _hsnState.Responder = _ => FakeHsnServiceState.JsonOk(SeveralPairsJson);

        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));

        using var firstRequest = AuthedPost("/api/hsn/lookup", token, new { productName = "Basmati rice" });
        using var first = await client.SendAsync(firstRequest);
        first.EnsureSuccessStatusCode();
        _hsnState.Responder = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);

        using var secondRequest = AuthedPost("/api/hsn/lookup", token, new { productName = "basmati RICE" });
        using var second = await client.SendAsync(secondRequest);
        second.EnsureSuccessStatusCode();

        var body = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            ["10063020 5", "10063020 0", "10063090 0.25"],
            DescribeSuggestions(body));
        Assert.Equal(1, _hsnState.CallCount);
    }

    [Fact]
    public async Task LookupHsn_NoMatch_ReturnsAnEmptyListAndDoesNotCacheIt()
    {
        _hsnState.Responder = _ => FakeHsnServiceState.JsonOk(NoMatchJson);

        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));

        using var responseRequest = AuthedPost("/api/hsn/lookup", token, new { productName = "haircut" });
        using var response = await client.SendAsync(responseRequest);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, body.GetProperty("suggestions").GetArrayLength());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(0, await db.HsnCaches.CountAsync());
    }

    [Fact]
    public async Task LookupHsn_InvalidPairsFromTheFinder_AreLeftOut()
    {
        _hsnState.Responder = _ => FakeHsnServiceState.JsonOk(PartlyInvalidJson);

        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));

        using var responseRequest = AuthedPost("/api/hsn/lookup", token, new { productName = "Laptop" });
        using var response = await client.SendAsync(responseRequest);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["84713010 18"], DescribeSuggestions(body));
    }

    [Fact]
    public async Task LookupHsn_FinderAnswersInTheOldShape_FailsWithoutCachingOrLeakingTheBody()
    {
        _hsnState.Responder = _ => FakeHsnServiceState.JsonOk(OldShapeJson);

        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));

        using var responseRequest = AuthedPost("/api/hsn/lookup", token, new { productName = "Paracetamol" });
        using var response = await client.SendAsync(responseRequest);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("taxScenarios", await response.Content.ReadAsStringAsync());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(0, await db.HsnCaches.CountAsync());
    }

    private static string[] DescribeSuggestions(JsonElement body)
        => body.GetProperty("suggestions")
            .EnumerateArray()
            .Select(item => $"{item.GetProperty("hsnCode").GetString()} {item.GetProperty("gstRate").GetDecimal():0.##}")
            .ToArray();
}
