using System.Text.Json.Nodes;
using HsnFinder.Api.Configuration;
using HsnFinder.Api.Models.Responses;
using HsnFinder.Api.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;

namespace HsnFinder.Api.Tests;

public sealed class HsnLookupServiceTests : IDisposable
{
    private static readonly string[] RiceCodes = ["10063020"];
    private const string RiceJson =
        """[{"hsn_number":"10063020","gst_rate":"5%"},{"hsn_number":"10063020","gst_rate":"0%"}]""";

    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 1024 });

    public void Dispose() => _cache.Dispose();

    [Fact]
    public async Task Lookup_JsonArrayReply_ReturnsThePairsMostLikelyFirst()
    {
        using var chatClient = FakeChatClient.Returning(RiceJson);
        var sut = CreateService(chatClient);

        var result = await sut.LookupAsync("Basmati rice");

        Assert.False(result.IsError);
        Assert.Equal(
            [new HsnSuggestion("10063020", "5%"), new HsnSuggestion("10063020", "0%")],
            result.Value);
    }

    [Theory]
    [InlineData("haircut")]
    [InlineData("asdfgh")]
    public async Task Lookup_EmptyArrayReply_ReturnsNoPairsAndCachesTheAnswer(string productName)
    {
        using var chatClient = FakeChatClient.Returning("[]");
        var sut = CreateService(chatClient);

        var first = await sut.LookupAsync(productName);
        var second = await sut.LookupAsync(productName);

        Assert.False(first.IsError);
        Assert.Empty(first.Value);
        Assert.False(second.IsError);
        Assert.Empty(second.Value);
        Assert.Equal(1, chatClient.CallCount);
    }

    [Fact]
    public async Task Lookup_ReplyWithInvalidItems_ReturnsOnlyTheValidPairs()
    {
        const string reply = """
            [
              {"hsn_number":"8517.13.00","gst_rate":"18%"},
              {"hsn_number":"85171400","gst_rate":"18"},
              {"hsn_number":"8517","gst_rate":"18%"}
            ]
            """;
        using var chatClient = FakeChatClient.Returning(reply);
        var sut = CreateService(chatClient);

        var result = await sut.LookupAsync("mobile phone");

        Assert.False(result.IsError);
        Assert.Equal([new HsnSuggestion("8517", "18%")], result.Value);
    }

    [Fact]
    public async Task Lookup_OldShapeEntryUnderTheUnversionedCacheKey_IsNotReadBack()
    {
        _cache.Set("hsn:rice", new { Name = "Rice", Hsn = RiceCodes }, new MemoryCacheEntryOptions { Size = 1 });
        using var chatClient = FakeChatClient.Returning(RiceJson);
        var sut = CreateService(chatClient);

        var result = await sut.LookupAsync("Rice");

        Assert.False(result.IsError);
        Assert.Equal(2, result.Value.Count);
        Assert.Equal(1, chatClient.CallCount);
    }

    [Fact]
    public async Task Lookup_EntryOverBudget_ReturnsAnswerWithoutCachingIt()
    {
        using var chatClient = FakeChatClient.Returning(RiceJson);
        var sut = CreateService(chatClient);
        var name = new string('a', 500);

        var first = await sut.LookupAsync(name);
        var second = await sut.LookupAsync(name);

        Assert.Equal(2, first.Value.Count);
        Assert.Equal(first.Value, second.Value);
        Assert.Equal(2, chatClient.CallCount);
    }

    [Fact]
    public async Task Lookup_SecondCallSameProductDifferentCase_UsesCache()
    {
        using var chatClient = FakeChatClient.Returning(RiceJson);
        var sut = CreateService(chatClient);

        var first = await sut.LookupAsync("Rice");
        var second = await sut.LookupAsync(" rice ");

        Assert.False(first.IsError);
        Assert.False(second.IsError);
        Assert.Equal(1, chatClient.CallCount);
    }

    [Fact]
    public async Task Lookup_SendsProductNameAndConfiguredOptions()
    {
        using var chatClient = FakeChatClient.Returning(RiceJson);
        var settings = CreateAiSettings();
        settings.WebSearch.Enabled = true;
        var sut = CreateService(chatClient, settings);

        await sut.LookupAsync("Basmati rice");

        Assert.Equal("Basmati rice", chatClient.LastMessages[^1].Text);
        Assert.NotNull(chatClient.LastOptions);
        Assert.IsType<HostedWebSearchTool>(Assert.Single(chatClient.LastOptions.Tools!));
    }

    [Fact]
    public async Task Lookup_SendsInstructionsAsSystemMessageAndProductNameAsUserMessage()
    {
        using var chatClient = FakeChatClient.Returning(RiceJson);
        var sut = CreateService(chatClient);

        await sut.LookupAsync("  toor dal ");

        Assert.Equal(2, chatClient.LastMessages.Count);
        var system = chatClient.LastMessages[0];
        Assert.Equal(ChatRole.System, system.Role);
        Assert.Equal(ExpectedSystemPrompt(), system.Text);
        Assert.DoesNotContain("toor dal", system.Text);
        var user = chatClient.LastMessages[1];
        Assert.Equal(ChatRole.User, user.Role);
        Assert.Equal("toor dal", user.Text);
    }

    [Fact]
    public async Task Lookup_ProductNameWithBraces_IsSentVerbatim()
    {
        const string productName = """{0} "x" {{y}}""";
        using var chatClient = FakeChatClient.Returning(RiceJson);
        var sut = CreateService(chatClient);

        var result = await sut.LookupAsync(productName);

        Assert.False(result.IsError);
        Assert.Equal(productName, chatClient.LastMessages[^1].Text);
    }

    [Fact]
    public async Task Lookup_ResponsesApi_SendsInstructionsAsSystemItemAndProductNameAsUserItem()
    {
        using var handler = new StubResponsesHandler(RiceJson);
        using var chatClient = handler.CreateResponsesChatClient();
        var sut = CreateService(chatClient);

        var result = await sut.LookupAsync(" basmati rice ");

        Assert.False(result.IsError);
        var input = JsonNode.Parse(handler.RequestBody!)!["input"]!.AsArray();
        Assert.Equal(2, input.Count);
        Assert.Equal("system", input[0]!["role"]!.GetValue<string>());
        var systemText = string.Concat(input[0]!["content"]!.AsArray().Select(part => part!["text"]!.GetValue<string>()));
        Assert.Equal(ExpectedSystemPrompt(), systemText);
        Assert.False(JsonNode.Parse(handler.RequestBody!)!["store"]!.GetValue<bool>());
        Assert.Equal("user", input[1]!["role"]!.GetValue<string>());
        var userPart = Assert.Single(input[1]!["content"]!.AsArray())!;
        Assert.Equal("basmati rice", userPart["text"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("I could not find that product.")]
    [InlineData("""Here you go: [{"hsn_number":"10063020","gst_rate":"5%"}]""")]
    [InlineData("""{"name":"Basmati rice","HSN":"10063020","tax_scenarios":[]}""")]
    [InlineData("")]
    public async Task Lookup_ReplyThatIsNotAJsonArray_ReturnsNoPairsWithoutCaching(string reply)
    {
        using var chatClient = FakeChatClient.Returning(reply);
        var sut = CreateService(chatClient);

        var first = await sut.LookupAsync("Unknown thing");
        var second = await sut.LookupAsync("Unknown thing");

        Assert.False(first.IsError);
        Assert.Empty(first.Value);
        Assert.False(second.IsError);
        Assert.Equal(2, chatClient.CallCount);
    }

    [Fact]
    public async Task Lookup_ReplyThatIsNotAJsonArray_LogsAReasonButNotTheModelText()
    {
        const string reply = "SECRET-MODEL-TEXT is not json";
        var logger = new RecordingLogger<HsnLookupService>();
        using var chatClient = FakeChatClient.Returning(reply);
        var sut = CreateService(chatClient, logger: logger);

        await sut.LookupAsync("Unknown thing");

        Assert.Contains(logger.Messages, message => message.Contains("not_json", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Messages, message => message.Contains("SECRET-MODEL-TEXT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Lookup_ProviderAlwaysThrows_RetriesThenReturnsUnavailable()
    {
        using var chatClient = new FakeChatClient((_, _, _) => throw new HttpRequestException("boom"));
        var pipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions { MaxRetryAttempts = 2, Delay = TimeSpan.Zero })
            .Build();
        var sut = CreateService(chatClient, pipeline: pipeline);

        var result = await sut.LookupAsync("Rice");

        Assert.Equal(3, chatClient.CallCount);
        Assert.True(result.IsError);
        Assert.Equal("ai_provider_unavailable", result.FirstError.Code);
        Assert.Equal("AI provider is currently unavailable.", result.FirstError.Description);

        var again = await sut.LookupAsync("Rice");

        Assert.True(again.IsError);
        Assert.Equal(6, chatClient.CallCount);
    }

    [Fact]
    public async Task Lookup_Cancelled_PropagatesCancellationWithoutRetryOrCaching()
    {
        using var cts = new CancellationTokenSource();
        var calls = 0;
        using var chatClient = new FakeChatClient(async (_, _, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                await cts.CancelAsync();
                throw new OperationCanceledException(cts.Token);
            }

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, RiceJson));
        });
        var pipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions { MaxRetryAttempts = 2, Delay = TimeSpan.Zero })
            .Build();
        var sut = CreateService(chatClient, pipeline: pipeline);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.LookupAsync("Rice", cts.Token));
        Assert.Equal(1, chatClient.CallCount);

        var second = await sut.LookupAsync("Rice");

        Assert.False(second.IsError);
        Assert.Equal(2, chatClient.CallCount);
    }

    [Fact]
    public async Task Lookup_ChatCompletionsApi_WithoutWebSearch_SendsNoToolsOrResponsesFields()
    {
        using var handler = new StubResponsesHandler(RiceJson);
        using var chatClient = handler.CreateChatCompletionsChatClient();
        var settings = CreateAiSettings();
        settings.Api = AiApi.ChatCompletions;
        settings.Verbosity = "low";
        var sut = CreateService(chatClient, settings);

        var result = await sut.LookupAsync("rice");

        Assert.False(result.IsError);
        Assert.EndsWith("/chat/completions", handler.RequestUri!.AbsolutePath);
        var body = JsonNode.Parse(handler.RequestBody!)!.AsObject();
        Assert.False(body.ContainsKey("text"));
        Assert.False(body.ContainsKey("tools"));
        Assert.False(body.ContainsKey("web_search_options"));
        Assert.False(body.ContainsKey("store"));
    }

    [Fact]
    public async Task Lookup_ChatCompletionsApi_WithWebSearch_SendsWebSearchOptionsOnly()
    {
        using var handler = new StubResponsesHandler(RiceJson);
        using var chatClient = handler.CreateChatCompletionsChatClient();
        var settings = CreateAiSettings();
        settings.Api = AiApi.ChatCompletions;
        settings.ReasoningEffort = "low";
        settings.WebSearch = new AiWebSearchSettings { Enabled = true, Country = "IN", ContextSize = "low" };
        var sut = CreateService(chatClient, settings);

        var result = await sut.LookupAsync("rice");

        Assert.False(result.IsError);
        var body = JsonNode.Parse(handler.RequestBody!)!.AsObject();
        Assert.False(body.ContainsKey("text"));
        Assert.False(body.ContainsKey("tools"));
        Assert.Equal("low", body["reasoning_effort"]!.GetValue<string>());
        var webSearch = Assert.IsType<JsonObject>(body["web_search_options"]);
        Assert.Empty(webSearch);
    }

    private HsnLookupService CreateService(
        IChatClient chatClient,
        AiSettings? aiSettings = null,
        ResiliencePipeline? pipeline = null,
        ILogger<HsnLookupService>? logger = null)
        => new(
            chatClient,
            Options.Create(aiSettings ?? CreateAiSettings()),
            Options.Create(new CacheSettings { TtlDays = 30 }),
            _cache,
            pipeline ?? ResiliencePipeline.Empty,
            logger ?? NullLogger<HsnLookupService>.Instance);

    private static string ExpectedSystemPrompt()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ExpectedSystemPrompt.txt"))
            .ReplaceLineEndings("\n")
            .TrimEnd('\n');

    private static AiSettings CreateAiSettings() => new()
    {
        Endpoint = "https://ai.example.test/v1",
        ApiKey = "test-key",
        Model = "test-model"
    };
}
