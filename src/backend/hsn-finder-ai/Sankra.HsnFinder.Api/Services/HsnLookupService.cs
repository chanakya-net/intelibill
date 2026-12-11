using ErrorOr;
using HsnFinder.Api.Configuration;
using HsnFinder.Api.Logging;
using HsnFinder.Api.Models.Responses;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Polly;

namespace HsnFinder.Api.Services;

public sealed class HsnLookupService(
    IChatClient chatClient,
    IOptions<AiSettings> aiSettings,
    IOptions<CacheSettings> cacheSettings,
    IMemoryCache cache,
    ResiliencePipeline resiliencePipeline,
    ILogger<HsnLookupService> logger) : IHsnLookupService
{
    // The version changes with the cached shape, so an entry written in an older shape is never read back.
    private const string CacheKeyPrefix = "hsn:v2:";

#pragma warning disable CA1062 // An explicit null guard on productName would change exception behavior.
    public async Task<ErrorOr<IReadOnlyList<HsnSuggestion>>> LookupAsync(
        string productName,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"{CacheKeyPrefix}{productName.ToLowerInvariant().Trim()}";
        var loggedName = LogText.SingleLine(productName);

        if (cache.TryGetValue(cacheKey, out IReadOnlyList<HsnSuggestion>? cached) && cached is not null)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Cache hit for product: {ProductName}", loggedName);
            }
            return ErrorOrFactory.From(cached);
        }

        try
        {
            var reply = await AskModelAsync(productName, cancellationToken);
            var parsed = HsnReplyParser.Parse(reply);
            LogParseOutcome(loggedName, reply, parsed);

            if (parsed.IsCacheable)
            {
                var ttlDays = cacheSettings.Value.TtlDays;
                cache.Set(cacheKey, parsed.Suggestions, TimeSpan.FromDays(ttlDays));
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Cached HSN result for {ProductName} with TTL {TtlDays} days", loggedName, ttlDays);
                }
            }

            return ErrorOrFactory.From(parsed.Suggestions);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Preserve fallback behavior for unexpected provider failures.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "All AI provider retries exhausted for {ProductName}", loggedName);
            return Error.Failure("ai_provider_unavailable", "AI provider is currently unavailable.");
        }
    }
#pragma warning restore CA1062

    private async Task<string> AskModelAsync(string productName, CancellationToken cancellationToken)
    {
        ChatMessage[] messages =
        [
            new(ChatRole.System, HsnSystemPrompt.Text),
            new(ChatRole.User, productName.Trim())
        ];

        return await resiliencePipeline.ExecuteAsync(
            async ct =>
            {
                var result = await chatClient.GetResponseAsync(messages, AiChatOptionsFactory.Create(aiSettings.Value), ct);
                return result.Text;
            },
            cancellationToken);
    }

    // The reply itself is never logged: it is model output and may echo anything. The reason and the length are
    // enough to tell a wrapped or truncated answer from an empty one.
    private void LogParseOutcome(string? loggedName, string reply, HsnReplyParseResult parsed)
    {
        if (parsed.FailureReason is not null)
        {
            logger.LogWarning(
                "Model reply for {ProductName} was not a JSON array ({Reason}, {ReplyLength} characters); returning no HSN pairs.",
                loggedName,
                parsed.FailureReason,
                reply.Length);
            return;
        }

        if (parsed.DroppedItems > 0)
        {
            logger.LogWarning(
                "Dropped {DroppedItems} invalid item(s) from the model reply for {ProductName}; kept {KeptItems}.",
                parsed.DroppedItems,
                loggedName,
                parsed.Suggestions.Count);
        }
    }
}
