using System.ClientModel;
using System.ClientModel.Primitives;
using HsnFinder.Api.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;

namespace HsnFinder.Api.Configuration;

public static class AiServiceCollectionExtensions
{
#pragma warning disable CA1062 // An explicit null guard on configuration would change exception behavior.
    public static IServiceCollection AddAiChatClient(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiSettings>()
            .Bind(configuration.GetSection(AiSettings.SectionName))
            .Validate(settings => IsHttpUrl(settings.Endpoint), "Ai:Endpoint must be an absolute http(s) URL.")
            .Validate(settings => !string.IsNullOrWhiteSpace(settings.ApiKey), "Ai:ApiKey is required.")
            .Validate(settings => !string.IsNullOrWhiteSpace(settings.Model), "Ai:Model is required.")
            .Validate(
                settings => string.IsNullOrWhiteSpace(settings.ReasoningEffort)
                    || AiChatOptionsFactory.TryParseReasoningEffort(settings.ReasoningEffort, out _),
                $"Ai:ReasoningEffort must be one of: {string.Join(", ", Enum.GetNames<ReasoningEffort>())}.")
            .ValidateOnStart();

        services.AddChatClient(serviceProvider =>
        {
            var settings = serviceProvider.GetRequiredService<IOptions<AiSettings>>().Value;
            var openAiClient = new OpenAIClient(
                new ApiKeyCredential(settings.ApiKey),
                new OpenAIClientOptions
                {
                    Endpoint = new Uri(settings.Endpoint),
                    RetryPolicy = new ClientRetryPolicy(0),
                    NetworkTimeout = TimeSpan.FromSeconds(10)
                });

            return settings.Api == AiApi.Responses
                ? CreateResponsesChatClient(openAiClient, settings.Model)
                : openAiClient.GetChatClient(settings.Model).AsIChatClient();
        });

        return services;
    }
#pragma warning restore CA1062

    // OpenAIClient.GetResponsesClient and AsIChatClient(ResponsesClient) are [Experimental("OPENAI001")].
#pragma warning disable OPENAI001
    private static IChatClient CreateResponsesChatClient(OpenAIClient openAiClient, string model)
        => openAiClient.GetResponsesClient().AsIChatClient(model);
#pragma warning restore OPENAI001

    private static bool IsHttpUrl(string? value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
