using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HsnFinder.Api.Configuration;
using HsnFinder.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace HsnFinder.Api.Tests;

public sealed class HsnEndpointTests
{
    private const string RiceJson =
        """[{"hsn_number":"10063020","gst_rate":"5%"},{"hsn_number":"10063020","gst_rate":"0%"}]""";

    // PostConfigure runs after every configuration source, so a developer's local appsettings.secrets.json
    // or user secrets cannot change what these tests see. It overrides the whole AiSettings object
    // (Endpoint, ApiKey, Model, Api, ReasoningEffort, Verbosity, Store, WebSearch), CacheSettings.TtlDays and
    // ApiKeySettings.Key.
    private static WebApplicationFactory<Program> CreateFactory(IChatClient chatClient, string aiModel = "test")
#pragma warning disable CA2000 // The host must survive setup and remain available to the fixture.
        => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
#pragma warning restore CA2000
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.PostConfigure<AiSettings>(settings =>
                {
                    settings.Endpoint = "https://api.openai.com/v1";
                    settings.ApiKey = "test";
                    settings.Model = aiModel;
                    settings.Api = AiApi.Responses;
                    settings.ReasoningEffort = null;
                    settings.Verbosity = null;
                    settings.Store = false;
                    settings.WebSearch = new AiWebSearchSettings();
                });
                services.PostConfigure<CacheSettings>(settings => settings.TtlDays = 30);
                services.PostConfigure<ApiKeySettings>(settings => settings.Key = "secret");

                services.RemoveAll<IChatClient>();
                services.AddSingleton(chatClient);
            });
        });

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, bool withKey = true)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (withKey)
        {
            client.DefaultRequestHeaders.Add("X-Api-Key", "secret");
        }

        return client;
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task ApiReference_ExposesLookupWithoutApiKey(string environment)
    {
        using var chatClient = FakeChatClient.Returning(RiceJson);
        await using var baseFactory = CreateFactory(chatClient);
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.UseEnvironment(environment));
        using var client = CreateClient(factory, withKey: false);

        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var scalar = await client.GetStringAsync("/scalar/v1");

        Assert.Equal("3.2.0", document.RootElement.GetProperty("openapi").GetString());
        Assert.True(document.RootElement.GetProperty("paths").GetProperty("/api/Hsn").TryGetProperty("post", out _));
        Assert.True(document.RootElement.GetProperty("paths").GetProperty("/api/v1/gst/{gstin}").TryGetProperty("get", out _));
        Assert.Equal("intelliBill GST Info Finder", document.RootElement.GetProperty("info").GetProperty("title").GetString());
        Assert.Contains("openapi/v1.json", scalar);
        Assert.Contains("intelliBill GST Info Finder", scalar);
    }

    [Fact]
    public async Task Post_WithoutApiKeyHeader_Returns401()
    {
        using var chatClient = FakeChatClient.Returning(RiceJson);
        await using var factory = CreateFactory(chatClient);
        using var client = CreateClient(factory, withKey: false);

        var response = await client.PostAsJsonAsync("/api/hsn", new { productName = "rice" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Post_ValidRequest_Returns200WithThePairsInOrder()
    {
        using var fake = FakeChatClient.Returning(RiceJson);
        await using var factory = CreateFactory(fake);
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync("/api/hsn", new { productName = "  Basmati rice " });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.GetProperty("success").GetBoolean());
        var data = body.RootElement.GetProperty("data");
        Assert.Equal(2, data.GetArrayLength());
        Assert.Equal("10063020", data[0].GetProperty("hsn_number").GetString());
        Assert.Equal("5%", data[0].GetProperty("gst_rate").GetString());
        Assert.Equal("0%", data[1].GetProperty("gst_rate").GetString());
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task Post_ModelRepliesWithEmptyArray_Returns200WithAnEmptyList()
    {
        using var chatClient = FakeChatClient.Returning("[]");
        await using var factory = CreateFactory(chatClient);
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync("/api/hsn", new { productName = "haircut" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(0, body.RootElement.GetProperty("data").GetArrayLength());
    }

    [Fact]
    public async Task Post_ModelRepliesWithSomethingElse_Returns200WithAnEmptyListAndNoModelText()
    {
        using var chatClient = FakeChatClient.Returning("SECRET-MODEL-TEXT, not json");
        await using var factory = CreateFactory(chatClient);
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync("/api/hsn", new { productName = "rice" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("SECRET-MODEL-TEXT", text);
        using var body = JsonDocument.Parse(text);
        Assert.True(body.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(0, body.RootElement.GetProperty("data").GetArrayLength());
    }

    [Theory]
    [InlineData(500, HttpStatusCode.OK, 1)]
    [InlineData(501, HttpStatusCode.BadRequest, 0)]
    public async Task Post_ProductNameBoundary_RejectsBeforeCallingProvider(int length, HttpStatusCode expected, int calls)
    {
        using var fake = FakeChatClient.Returning(RiceJson);
        await using var factory = CreateFactory(fake);
        using var client = CreateClient(factory);

        using var response = await client.PostAsJsonAsync("/api/hsn", new { productName = new string('a', length) });

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(calls, fake.CallCount);
    }

    [Fact]
    public async Task Post_EmptyProductName_Returns400()
    {
        using var fake = FakeChatClient.Returning(RiceJson);
        await using var factory = CreateFactory(fake);
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync("/api/hsn", new { productName = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, fake.CallCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Post_ProviderFailureWhileCallerIsWaiting_RetriesTwiceThenReturns503(bool timedOut)
    {
        Exception failure = timedOut ? new TaskCanceledException("network timeout") : new InvalidOperationException("provider down");
        using var fake = new FakeChatClient((_, _, _) => throw failure);
        await using var factory = CreateFactory(fake);
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync("/api/hsn", new { productName = "rice" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(body.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("AI provider is currently unavailable.", body.RootElement.GetProperty("error").GetString());
        Assert.Equal(3, fake.CallCount);
    }

    [Fact]
    public async Task CallerCancellation_StopsTheRegisteredRetryPipeline()
    {
        using var caller = new CancellationTokenSource();
        using var fake = new FakeChatClient(async (_, _, token) =>
        {
            await caller.CancelAsync();
            throw new OperationCanceledException(token);
        });
        await using var factory = CreateFactory(fake);
        using var scope = factory.Services.CreateScope();
        var lookup = scope.ServiceProvider.GetRequiredService<IHsnLookupService>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup.LookupAsync("Rice", caller.Token));

        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task Host_MissingAiModel_FailsToStart()
    {
        using var chatClient = FakeChatClient.Returning(RiceJson);
        await using var factory = CreateFactory(chatClient, aiModel: "");

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var validation = ex as OptionsValidationException
            ?? ex.InnerException as OptionsValidationException
            ?? (ex as AggregateException)?.InnerExceptions.OfType<OptionsValidationException>().FirstOrDefault();
        Assert.NotNull(validation);
        Assert.Contains("Ai:Model is required.", validation.Message);
    }
}
