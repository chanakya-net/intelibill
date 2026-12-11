using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OpenTelemetry;
using static Intelibill.Integration.Tests.Features.Hsn.HsnLookupTestApi;

namespace Intelibill.Integration.Tests.Features.Hsn;

[Collection("Integration Tests")]
public sealed class ShopGstLookupTests : IAsyncLifetime, IDisposable
{
    private const string LookupRoute = "/api/shops/gst-lookup";
    private const string Gstin = "29ABCDE1234F1ZW";
    private const string FinderJson = """
        {
          "success":true, "data":{
            "gstin":"29ABCDE1234F1ZW", "legalName":"Example Stationery Private Limited", "tradeName":"Example Stationery",
            "status":"Active", "taxpayerType":"Regular", "eInvoiceEnabled":false, "provider":"IndiaCos", "isTestData":false,
            "address":{"full":"Provider address","city":"Bengaluru","district":"Bengaluru Urban","state":"Karnataka",
                       "stateCode":"29","pincode":"560004"},
            "sourceDetails":{"return_filings":[{"form":"GSTR3B"}], "pan":"ABCDE1234F"}
          }, "error":null
        }
        """;
    private readonly FakeHsnServiceState _upstream = new() { Responder = _ => FakeHsnServiceState.JsonOk(FinderJson) };
    private readonly ApiWebApplicationFactory _factory;

    public ShopGstLookupTests(PostgreSqlTestFixture fixture)
    {
        _factory = new ApiWebApplicationFactory(fixture, services =>
        {
            services.AddSingleton(_upstream);
            services.AddHttpClient("ShopGstLookup")
                .ConfigurePrimaryHttpMessageHandler(sp => new FakeHsnHttpMessageHandler(sp.GetRequiredService<FakeHsnServiceState>()));
        });
    }

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Lookup_ReturnsOnlyPrefillAndLookupId()
    {
        _upstream.Responder = request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/api/v1/gst/" + Gstin, request.RequestUri?.AbsolutePath);
            Assert.True(Sdk.SuppressInstrumentation);
            return FakeHsnServiceState.JsonOk(FinderJson);
        };
        using var client = CreateClient(_factory);
        var token = await RegisterAsync(client);

        using var request = AuthedPost(LookupRoute, token, new { gstin = Gstin.ToLowerInvariant() });
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var preview = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(Guid.Empty, preview.GetProperty("lookupId").GetGuid());
        Assert.Equal(Gstin, preview.GetProperty("gstin").GetString());
        Assert.Equal("Provider address", preview.GetProperty("address").GetProperty("full").GetString());
        Assert.False(preview.GetProperty("eInvoiceEnabled").GetBoolean());
        Assert.False(preview.TryGetProperty("sourceDetails", out _));
        Assert.Equal(1, _upstream.CallCount);
    }

    [Fact]
    public async Task CreateShop_StoresTheFullResponseAndReviewedDetailsTogether()
    {
        using var client = CreateClient(_factory);
        var token = await RegisterAsync(client);
        var lookupId = await LookupIdAsync(client, token);
        await using var db = new NpgsqlConnection(_factory.MigratorConnectionString);
        await db.OpenAsync();
        await using var count = new NpgsqlCommand("SELECT count(*) FROM shop_gst_lookup_snapshots", db);
        Assert.Equal(0L, await count.ExecuteScalarAsync());

        using var createdRequest = AuthedPost("/api/shops", token, CreateRequest(lookupId));
        using var created = await client.SendAsync(createdRequest);
        created.EnsureSuccessStatusCode();
        var shop = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("activeShopId").GetGuid();

        await using var select = new NpgsqlCommand("""
            SELECT shops.name, shops.address, snapshot.gstin, snapshot.provider, snapshot.response_json::text
            FROM shop_gst_lookup_snapshots snapshot JOIN shops ON shops.id = snapshot.shop_id
            WHERE shops.id = @shop
            """, db);
        select.Parameters.AddWithValue("shop", shop);
        await using var record = await select.ExecuteReaderAsync();
        Assert.True(await record.ReadAsync());
        Assert.Equal("Reviewed shop name", record.GetString(0));
        Assert.Equal("Reviewed shop address", record.GetString(1));
        Assert.Equal(Gstin, record.GetString(2));
        Assert.Equal("IndiaCos", record.GetString(3));
        using var expected = JsonDocument.Parse(FinderJson);
        using var stored = JsonDocument.Parse(record.GetString(4));
        Assert.True(JsonElement.DeepEquals(expected.RootElement, stored.RootElement));
        Assert.Equal(1, _upstream.CallCount);
    }

    [Fact]
    public async Task CreateShop_RejectsForeignLookupIdAndLetsUserContinueManually()
    {
        using var client = CreateClient(_factory);
        var first = await RegisterAsync(client);
        var second = await RegisterAsync(client);
        var lookupId = await LookupIdAsync(client, first);

        using var rejectedRequest = AuthedPost("/api/shops", second, CreateRequest(lookupId));
        using var rejected = await client.SendAsync(rejectedRequest);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Contains("Shop.GstLookupExpired", await rejected.Content.ReadAsStringAsync());

        using var manualRequest = AuthedPost("/api/shops", second, CreateRequest(null));
        using var manual = await client.SendAsync(manualRequest);
        manual.EnsureSuccessStatusCode();
        await using var db = new NpgsqlConnection(_factory.MigratorConnectionString);
        await db.OpenAsync();
        await using var count = new NpgsqlCommand("SELECT count(*) FROM shop_gst_lookup_snapshots", db);
        Assert.Equal(0L, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task CreateShop_RejectsLookupWhenTheReviewedGstinChanges()
    {
        using var client = CreateClient(_factory);
        var token = await RegisterAsync(client);
        var lookupId = await LookupIdAsync(client, token);

        using var rejectedRequest = AuthedPost("/api/shops", token, CreateRequest(lookupId, "29ABCDE1234F2ZV"));
        using var rejected = await client.SendAsync(rejectedRequest);

        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Contains("Shop.GstLookupExpired", await rejected.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Lookup_WithInvalidChecksum_StopsBeforeCallingFinder()
    {
        using var client = CreateClient(_factory);
        var token = await RegisterAsync(client);

        using var responseRequest = AuthedPost(LookupRoute, token, new { gstin = "29ABCDE1234F1Z5" });
        using var response = await client.SendAsync(responseRequest);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, _upstream.CallCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, HttpStatusCode.NotFound, "Shop.GstLookupNotFound")]
    [InlineData(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, "Shop.GstLookupUnavailable")]
    [InlineData(HttpStatusCode.Unauthorized, HttpStatusCode.ServiceUnavailable, "Shop.GstLookupUnavailable")]
    public async Task Lookup_MapsFinderFailuresWithoutExposingUpstreamDetails(
        HttpStatusCode finderStatus,
        HttpStatusCode expected,
        string errorCode)
    {
        _upstream.Responder = _ => new HttpResponseMessage(finderStatus) { Content = new StringContent("private upstream detail") };
        using var client = CreateClient(_factory);
        var token = await RegisterAsync(client);

        using var responseRequest = AuthedPost(LookupRoute, token, new { gstin = Gstin });
        using var response = await client.SendAsync(responseRequest);

        Assert.Equal(expected, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(errorCode, body);
        Assert.DoesNotContain("private upstream detail", body);
        Assert.Equal(1, _upstream.CallCount);
    }

    [Fact]
    public async Task Lookup_WithPendingRegistration_ReturnsRetryAfter()
    {
        _upstream.Responder = _ => new HttpResponseMessage(HttpStatusCode.Accepted)
        {
            Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(45)) }
        };
        using var client = CreateClient(_factory);
        var token = await RegisterAsync(client);

        using var responseRequest = AuthedPost(LookupRoute, token, new { gstin = Gstin });
        using var response = await client.SendAsync(responseRequest);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(45), response.Headers.RetryAfter?.Delta);
        Assert.Equal(45, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("retryAfterSeconds").GetInt32());
    }

    [Fact]
    public async Task Lookup_WithExcessiveRetryAfter_CapsDelayToFiveMinutes()
    {
        _upstream.Responder = _ => new HttpResponseMessage(HttpStatusCode.Accepted)
        {
            Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(12)) }
        };
        using var client = CreateClient(_factory);
        var token = await RegisterAsync(client);

        using var responseRequest = AuthedPost(LookupRoute, token, new { gstin = Gstin });
        using var response = await client.SendAsync(responseRequest);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(300), response.Headers.RetryAfter?.Delta);
        Assert.Equal(300, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("retryAfterSeconds").GetInt32());
    }

    [Fact]
    public async Task AdditionalShop_LookupAndCreateStoreTheFullResponseAndReviewedDetailsTogether()
    {
        using var client = CreateClient(_factory);
        var firstToken = await RegisterAsync(client);
        var shopToken = await CreateShopAsync(client, firstToken);
        var lookupId = await LookupIdAsync(client, shopToken);

        using var createdRequest = AuthedPost("/api/shops", shopToken, CreateRequest(lookupId));
        using var created = await client.SendAsync(createdRequest);
        created.EnsureSuccessStatusCode();
        var secondShop = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("activeShopId").GetGuid();

        await using var db = new NpgsqlConnection(_factory.MigratorConnectionString);
        await db.OpenAsync();
        await using var select = new NpgsqlCommand("""
            SELECT shops.name, shops.address, snapshot.gstin, snapshot.provider, snapshot.response_json::text
            FROM shop_gst_lookup_snapshots snapshot JOIN shops ON shops.id = snapshot.shop_id
            WHERE shops.id = @shop
            """, db);
        select.Parameters.AddWithValue("shop", secondShop);
        await using var record = await select.ExecuteReaderAsync();
        Assert.True(await record.ReadAsync());
        Assert.Equal("Reviewed shop name", record.GetString(0));
        Assert.Equal("Reviewed shop address", record.GetString(1));
        Assert.Equal(Gstin, record.GetString(2));
        Assert.Equal("IndiaCos", record.GetString(3));
        using var expected = JsonDocument.Parse(FinderJson);
        using var stored = JsonDocument.Parse(record.GetString(4));
        Assert.True(JsonElement.DeepEquals(expected.RootElement, stored.RootElement));
        Assert.Equal(1, _upstream.CallCount);
    }

    [Fact]
    public async Task AdditionalShop_RejectsFirstShopLookupIdAcrossScopeChange()
    {
        using var client = CreateClient(_factory);
        var firstToken = await RegisterAsync(client);
        var firstLookupId = await LookupIdAsync(client, firstToken);
        var shopToken = await CreateShopAsync(client, firstToken);

        using var rejectedRequest = AuthedPost("/api/shops", shopToken, CreateRequest(firstLookupId));
        using var rejected = await client.SendAsync(rejectedRequest);

        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Contains("Shop.GstLookupExpired", await rejected.Content.ReadAsStringAsync());
    }

    private static async Task<Guid> LookupIdAsync(HttpClient client, string token)
    {
        using var responseRequest = AuthedPost(LookupRoute, token, new { gstin = Gstin });
        using var response = await client.SendAsync(responseRequest);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("lookupId").GetGuid();
    }

    private static object CreateRequest(Guid? lookupId, string gstin = Gstin) => new
    {
        name = "Reviewed shop name",
        address = "Reviewed shop address",
        city = "Bengaluru",
        state = "Karnataka",
        pincode = "560004",
        gstNumber = gstin,
        gstLookupId = lookupId,
        taxProfile = new { taxRegime = "Regular", stateCode = "29", eInvoiceStatus = "BelowThreshold" }
    };
}
