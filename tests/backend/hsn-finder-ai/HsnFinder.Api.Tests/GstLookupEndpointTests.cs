using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HsnFinder.Api.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HsnFinder.Api.Tests;

public sealed class GstLookupEndpointTests
{
    private const int PermitLimit = 2;
    private const string Gstin = "27AAOCM9194L2ZF";
    private const string Route = "/api/v1/gst/";
    private const string IndiaCosJson = """
        {
          "gstin":"27AAOCM9194L2ZF", "legal_name":"Example Ltd", "trade_name":"Example",
          "pan":"AAOCM9194L", "status":"Active", "taxpayer_type":"Regular", "constitution":"Company",
          "registration_date":"2017-07-01", "cancellation_date":null, "einvoice_enabled":true,
          "address":{"full":"Main Street", "state_code":"27", "city":"Mumbai", "pincode":"400001"},
          "jurisdiction":{"state":"State Ward", "centre":"Centre Range"}, "nature_of_business":["Retail"],
          "filing_compliance":{"score":100}, "return_filings":[{"form":"GSTR3B"}]
        }
        """;
    private const string GstinApiJson = """
        {
          "success":true, "profile_complete":true, "credits_remaining":10,
          "data":{
            "gstin":"27AAOCM9194L2ZF", "legal_name":"Example Ltd", "trade_name":"Example",
            "status":"Active", "taxpayer_type":"Regular", "business_constitution":"Company",
            "registration_date":"2017-07-01", "cancellation_date":null, "einvoice_status":"Yes",
            "address":"Main Street", "state_code":"27", "city":"Mumbai", "pincode":"400001",
            "state_jurisdiction":"State Ward", "centre_jurisdiction":"Centre Range", "nature_of_business":["Retail"],
            "block_status":"Unblocked"
          }
        }
        """;

    [Theory]
    [InlineData("IndiaCos", IndiaCosJson, "https://indiacos.com/api/v1/gst/" + Gstin)]
    [InlineData("GstinApi", GstinApiJson, "https://www.gstinapi.in/v1/gstin/" + Gstin + "?include=profile")]
    public async Task Get_WithEitherProvider_ReturnsStableRegistrationFields(string provider, string json, string expectedUri)
    {
        using var upstream = new StubGstProvider(HttpStatusCode.OK, json);
        await using var factory = CreateFactory(upstream, provider);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "shared-key");

        using var response = await client.GetAsync(Route + Gstin.ToLowerInvariant());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.True(body.RootElement.GetProperty("success").GetBoolean());
        var data = body.RootElement.GetProperty("data");
        Assert.Equal(Gstin, data.GetProperty("gstin").GetString());
        Assert.Equal("Example Ltd", data.GetProperty("legalName").GetString());
        Assert.Equal("Example", data.GetProperty("tradeName").GetString());
        Assert.Equal("AAOCM9194L", data.GetProperty("pan").GetString());
        Assert.Equal("Active", data.GetProperty("status").GetString());
        Assert.Equal("Regular", data.GetProperty("taxpayerType").GetString());
        Assert.Equal("Company", data.GetProperty("constitution").GetString());
        Assert.Equal("2017-07-01", data.GetProperty("registrationDate").GetString());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("cancellationDate").ValueKind);
        Assert.Equal("State Ward", data.GetProperty("stateJurisdiction").GetString());
        Assert.Equal("Centre Range", data.GetProperty("centreJurisdiction").GetString());
        Assert.True(data.GetProperty("eInvoiceEnabled").GetBoolean());
        Assert.Equal("Retail", data.GetProperty("natureOfBusiness")[0].GetString());
        Assert.Equal("Main Street", data.GetProperty("address").GetProperty("full").GetString());
        Assert.Equal("Mumbai", data.GetProperty("address").GetProperty("city").GetString());
        Assert.Equal("27", data.GetProperty("address").GetProperty("stateCode").GetString());
        Assert.Equal("400001", data.GetProperty("address").GetProperty("pincode").GetString());

        Assert.False(data.GetProperty("isTestData").GetBoolean());
        Assert.Equal(provider, data.GetProperty("provider").GetString());
        var details = data.GetProperty("sourceDetails");
        Assert.False(details.TryGetProperty("credits_remaining", out _));
        if (provider == "IndiaCos")
        {
            Assert.Equal(100, details.GetProperty("filing_compliance").GetProperty("score").GetInt32());
            Assert.Equal("GSTR3B", details.GetProperty("return_filings")[0].GetProperty("form").GetString());
            Assert.Equal(new AuthenticationHeaderValue("Bearer", "indiacos-key"), upstream.Authorization);
            Assert.Null(upstream.ApiKey);
        }
        else
        {
            Assert.Equal("Unblocked", details.GetProperty("block_status").GetString());
            Assert.Equal("gstinapi-key", upstream.ApiKey);
            Assert.Null(upstream.Authorization);
        }

        Assert.Equal(expectedUri, upstream.RequestUri?.AbsoluteUri);
        Assert.Equal(1, upstream.Calls);
    }

    [Theory]
    [InlineData("IndiaCos", IndiaCosJson)]
    [InlineData("GstinApi", GstinApiJson)]
    public async Task Get_ReusesFullRegistrationForTheSameNormalizedGstin(string provider, string json)
    {
        using var upstream = new StubGstProvider(HttpStatusCode.OK, json);
        await using var factory = CreateFactory(upstream, provider);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "shared-key");

        using var first = await client.GetAsync(Route + Gstin.ToLowerInvariant());
        using var repeat = await client.GetAsync(Route + Gstin);
        using var firstBody = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        using var repeatBody = JsonDocument.Parse(await repeat.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.True(JsonElement.DeepEquals(firstBody.RootElement, repeatBody.RootElement));
        Assert.Equal(1, upstream.Calls);
    }

    [Fact]
    public async Task Get_RefreshBypassesCacheAndPendingIsNotReused()
    {
        using var upstream = new StubGstProvider(HttpStatusCode.OK, IndiaCosJson);
        await using var factory = CreateFactory(upstream, permitLimit: 4);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "shared-key");

        using var first = await client.GetAsync(Route + Gstin);
        upstream.Status = HttpStatusCode.Accepted;
        using var refresh = await client.GetAsync(Route + Gstin + "?refresh=true");
        upstream.Status = HttpStatusCode.OK;
        upstream.Json = IndiaCosJson.Replace("Example Ltd", "Updated Ltd", StringComparison.Ordinal);
        using var updated = await client.GetAsync(Route + Gstin);
        using var repeat = await client.GetAsync(Route + Gstin);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, refresh.StatusCode);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Contains("Updated Ltd", await repeat.Content.ReadAsStringAsync());
        Assert.Equal(3, upstream.Calls);
    }

#pragma warning disable CA1062 // An explicit null guard on key would change exception behavior.
    [Theory]
    [InlineData("", "27AAOCM9194L2ZF", HttpStatusCode.Unauthorized)]
    [InlineData("wrong-key", "27AAOCM9194L2ZF", HttpStatusCode.Unauthorized)]
    [InlineData("shared-key", "invalid", HttpStatusCode.BadRequest)]
    [InlineData("shared-key", "%20", HttpStatusCode.BadRequest)]
    [InlineData("shared-key", "27AAOCM9194L2ZF?refresh=maybe", HttpStatusCode.BadRequest)]
    public async Task Get_RejectsUnauthorizedOrInvalidRequestsLocally(string key, string identifier, HttpStatusCode status)
    {
        using var upstream = new StubGstProvider(HttpStatusCode.OK, IndiaCosJson);
        await using var factory = CreateFactory(upstream);
        using var client = factory.CreateClient();
        if (key.Length > 0)
        {
            client.DefaultRequestHeaders.Add("X-Api-Key", key);
        }

        using var response = await client.GetAsync(Route + identifier);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(0, upstream.Calls);
    }
#pragma warning restore CA1062

    [Theory]
    [InlineData(HttpStatusCode.Accepted, HttpStatusCode.Accepted, 45)]
    [InlineData(HttpStatusCode.NotFound, HttpStatusCode.NotFound, null)]
    [InlineData(HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, null)]
    [InlineData(HttpStatusCode.Unauthorized, HttpStatusCode.ServiceUnavailable, null)]
    [InlineData(HttpStatusCode.PaymentRequired, HttpStatusCode.ServiceUnavailable, null)]
    [InlineData(HttpStatusCode.TooManyRequests, HttpStatusCode.ServiceUnavailable, 60)]
    [InlineData(HttpStatusCode.BadGateway, HttpStatusCode.ServiceUnavailable, null)]
    [InlineData(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, 60)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.BadGateway, null)]
    public async Task Get_MapsProviderStatusWithoutExposingProviderError(
        HttpStatusCode providerStatus,
        HttpStatusCode status,
        int? retryAfter)
    {
        using var upstream = new StubGstProvider(providerStatus, """{"message":"private-provider-message"}""", retryAfter);
        await using var factory = CreateFactory(upstream);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "shared-key");

        using var response = await client.GetAsync(Route + Gstin + "?refresh=true");
        var text = await response.Content.ReadAsStringAsync();
        using var body = JsonDocument.Parse(text);

        Assert.Equal(status, response.StatusCode);
        Assert.False(body.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("data").ValueKind);
        Assert.DoesNotContain("private-provider-message", text);
        Assert.Equal(retryAfter, response.Headers.RetryAfter?.Delta?.TotalSeconds);
        Assert.Equal("?refresh=true", upstream.RequestUri?.Query);
        Assert.Equal(1, upstream.Calls);
    }

    [Theory]
    [InlineData("IndiaCos")]
    [InlineData("GstinApi")]
    public async Task Get_WithoutSelectedProviderKey_Returns503WithoutCallingUpstream(string provider)
    {
        using var upstream = new StubGstProvider(HttpStatusCode.OK, IndiaCosJson);
        await using var factory = CreateFactory(upstream, provider, configureProviderKeys: false);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "shared-key");

        using var response = await client.GetAsync(Route + Gstin);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(0, upstream.Calls);
    }

    [Theory]
    [InlineData("IndiaCos", "{")]
    [InlineData("IndiaCos", """{"gstin":"24AAOCM9194L2ZF"}""")]
    [InlineData("GstinApi", """{"success":false,"data":{"gstin":"27AAOCM9194L2ZF"}}""")]
    [InlineData("GstinApi", """{"success":true,"data":{"gstin":"24AAOCM9194L2ZF"}}""")]
    public async Task Get_RejectsMalformedOrUnrelatedProviderRecords(string provider, string json)
    {
        using var upstream = new StubGstProvider(HttpStatusCode.OK, json);
        await using var factory = CreateFactory(upstream, provider);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "shared-key");

        using var response = await client.GetAsync(Route + Gstin);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(1, upstream.Calls);
    }

    [Fact]
    public async Task Get_MarksGstinApiSampleAsTestData()
    {
        const string sample = """{"success":true,"test":true,"data":{"gstin":"00AAAAA0000A1ZT","status":"Active"}}""";
        using var upstream = new StubGstProvider(HttpStatusCode.OK, sample);
        await using var factory = CreateFactory(upstream, "GstinApi");
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "shared-key");

        using var response = await client.GetAsync(Route + "00AAAAA0000A1ZT");
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(body.RootElement.GetProperty("data").GetProperty("isTestData").GetBoolean());
    }

    [Fact]
    public async Task Get_WithEmptyIndiaCosAddressObject_ReturnsNullAddress()
    {
        const string json = """{"gstin":"27AAOCM9194L2ZF","legal_name":"Example Ltd","address":{}}""";
        using var upstream = new StubGstProvider(HttpStatusCode.OK, json);
        await using var factory = CreateFactory(upstream, "IndiaCos");
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "shared-key");

        using var response = await client.GetAsync(Route + Gstin);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("data").GetProperty("address").ValueKind);
    }

    [Fact]
    public async Task Get_ExhaustsGstRateLimitWithoutBlockingHsn()
    {
        using var upstream = new StubGstProvider(HttpStatusCode.OK, IndiaCosJson);
        await using var factory = CreateFactory(upstream);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "shared-key");

        for (var index = 0; index < PermitLimit; index++)
        {
            using var response = await client.GetAsync(Route + Gstin);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var limited = await client.GetAsync(Route + Gstin);
        using var hsn = await client.PostAsJsonAsync("/api/hsn", new { productName = "rice" });

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(HttpStatusCode.OK, hsn.StatusCode);
        Assert.Equal(1, upstream.Calls);
    }

    private static WebApplicationFactory<Program> CreateFactory(
        StubGstProvider upstream,
        string provider = "IndiaCos",
        bool configureProviderKeys = true,
        int permitLimit = PermitLimit) =>
#pragma warning disable CA2000 // The host must survive setup and remain available to the fixture.
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
#pragma warning restore CA2000
        {
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["GstLookup:Provider"] = provider,
                    ["GstLookup:IndiaCos:ApiKey"] = configureProviderKeys ? "indiacos-key" : "",
                    ["GstLookup:GstinApi:ApiKey"] = configureProviderKeys ? "gstinapi-key" : ""
                }));
            builder.ConfigureServices(services =>
            {
                services.PostConfigure<AiSettings>(settings =>
                {
                    settings.Endpoint = "https://api.openai.com/v1";
                    settings.ApiKey = "test";
                    settings.Model = "test";
                    settings.Api = AiApi.Responses;
                    settings.ReasoningEffort = null;
                    settings.Verbosity = null;
                    settings.Store = false;
                    settings.WebSearch = new AiWebSearchSettings();
                });
                services.PostConfigure<RateLimitSettings>(settings =>
                {
                    settings.PermitLimit = permitLimit;
                    settings.WindowSeconds = 60;
                });
                services.PostConfigure<ApiKeySettings>(settings => settings.Key = "shared-key");
                services.RemoveAll<IChatClient>();
                services.AddSingleton<IChatClient>(FakeChatClient.Returning("[]"));
                services.AddHttpClient("GstProviderHttpClient").ConfigurePrimaryHttpMessageHandler(() => upstream);
            });
        });

    private sealed class StubGstProvider(HttpStatusCode status, string json, int? retryAfter = null) : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = status;
        public string Json { get; set; } = json;
        public int Calls { get; private set; }
        public Uri? RequestUri { get; private set; }
        public AuthenticationHeaderValue? Authorization { get; private set; }
        public string? ApiKey { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            RequestUri = request.RequestUri;
            Authorization = request.Headers.Authorization;
            ApiKey = request.Headers.TryGetValues("X-Api-Key", out var values) ? values.Single() : null;

            var response = new HttpResponseMessage(Status) { Content = new StringContent(Json) };
            if (retryAfter is int seconds)
            {
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
            }

            return Task.FromResult(response);
        }
    }
}
