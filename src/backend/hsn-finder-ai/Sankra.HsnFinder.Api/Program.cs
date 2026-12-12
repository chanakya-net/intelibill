using HsnFinder.Api.Configuration;
using HsnFinder.Api.Middleware;
using HsnFinder.Api.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;
using Scalar.AspNetCore;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddJsonFile("appsettings.secrets.json", optional: true, reloadOnChange: true);
builder.Configuration.AddUserSecrets<Program>(optional: true, reloadOnChange: true);

builder.Services.AddControllers();
builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.SuppressModelStateInvalidFilter = true;
});
const string serviceTitle = "intelliBill GST Info Finder";
builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Info.Title = serviceTitle;
    return Task.CompletedTask;
}));
builder.Services.AddAiChatClient(builder.Configuration);
builder.Services.AddGstLookup(builder.Configuration);
builder.Services.Configure<ApiKeySettings>(builder.Configuration.GetSection("ApiKey"));
builder.Services.Configure<CacheSettings>(builder.Configuration.GetSection("Cache"));
builder.Services.Configure<RateLimitSettings>(builder.Configuration.GetSection("RateLimit"));

LookupStartup.AddRateLimiting(builder);
LookupStartup.AddHsnLookup(builder);

builder.Services.AddTransient<ApiKeyMiddleware>();

var app = builder.Build();

app.MapOpenApi();
app.MapScalarApiReference(options => options.WithTitle(serviceTitle));

app.UseHttpsRedirection();
app.UseApiKeyAuthentication();
app.UseRateLimiter();
app.MapControllers();

app.Run();

file static class LookupStartup
{
    internal static void AddRateLimiting(WebApplicationBuilder builder)
    {
        builder.Services.AddRateLimiter();
        builder.Services.AddOptions<RateLimiterOptions>().Configure<IOptions<RateLimitSettings>>((options, settings) =>
        {
            var limits = settings.Value;
            var permitLimit = limits.PermitLimit > 0 ? limits.PermitLimit : 10;
            var windowSeconds = limits.WindowSeconds > 0 ? limits.WindowSeconds : 60;

            options.OnRejected = async (context, token) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await context.HttpContext.Response.WriteAsync("Rate limit exceeded. Try again later.", token);
            };

            options.AddPolicy("api-key-policy", LookupRateLimit);
            options.AddPolicy("gst-lookup-policy", LookupRateLimit);

            RateLimitPartition<string> LookupRateLimit(HttpContext context)
            {
                var apiKey = context.Request.Headers["X-Api-Key"].ToString();

                return RateLimitPartition.GetFixedWindowLimiter(
                    apiKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permitLimit,
                        Window = TimeSpan.FromSeconds(windowSeconds),
                        QueueLimit = 0,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                    });
            }
        });
    }

    internal static void AddHsnLookup(WebApplicationBuilder builder)
    {
        // Framework caches may write unsized entries. Reserve this cache for HSN only.
        builder.Services.AddSingleton(_ => new MemoryCache(new MemoryCacheOptions { SizeLimit = 32 * 1024 * 1024 }));
        builder.Services.AddScoped<IHsnLookupService, HsnLookupService>();
        builder.Services.AddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("AiResilience");
            var pipelineBuilder = new ResiliencePipelineBuilder();

            pipelineBuilder.AddRetry(new RetryStrategyOptions
            {
                // SDK network timeouts can surface as cancellation even while the caller is still waiting.
                ShouldHandle = args => ValueTask.FromResult(
                    args.Outcome.Exception is not null && !args.Context.CancellationToken.IsCancellationRequested),
                MaxRetryAttempts = 2,
                BackoffType = DelayBackoffType.Exponential,
                OnRetry = args =>
                {
                    logger.LogWarning("Retrying AI provider call, attempt {Attempt}", args.AttemptNumber + 1);
                    return ValueTask.CompletedTask;
                }
            });

            return pipelineBuilder.Build();
        });
    }
}
