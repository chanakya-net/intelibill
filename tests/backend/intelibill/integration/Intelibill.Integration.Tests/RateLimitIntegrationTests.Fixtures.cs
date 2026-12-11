using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Api.Controllers;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Services.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Xunit;

namespace Intelibill.Integration.Tests;

public sealed partial class RateLimitIntegrationTests
{
    private WebApplicationFactory<Program> CreateRateLimitFactory(
        Dictionary<string, string?>? configuration = null,
        Action<IServiceCollection>? configureServices = null)
        => _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:Limit"] = "2",
                    ["RateLimiting:PeriodInMinutes"] = "1",
                    ["RateLimiting:BackoffMinutes"] = "3"
                });
                if (configuration is not null)
                {
                    configBuilder.AddInMemoryCollection(configuration);
                }
            });

            builder.ConfigureServices(services =>
            {
                services.AddControllers()
                    .AddApplicationPart(typeof(RateLimitTestController).Assembly);

                services.RemoveAll<IAtomicRateLimitStore>();
                services.AddSingleton<IAtomicRateLimitStore, PostgresRateLimitStore>();
                configureServices?.Invoke(services);
            });
        });

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string url, object body, string peer)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add(RateLimitTestPeers.Header, peer);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string url, string peer, string? forwardedFor = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(RateLimitTestPeers.Header, peer);
        if (forwardedFor is not null)
        {
            request.Headers.Add("X-Forwarded-For", forwardedFor);
        }

        return await client.SendAsync(request);
    }

    /// <summary>
    /// Everything a caller can observe except the per-request trace id: status, the limit headers,
    /// and the body's title, detail and message, with Retry-After apart because it is a countdown.
    /// </summary>
    private static async Task<(string Visible, int? RetryAfter)> PublicOutcomeAsync(HttpResponseMessage response)
    {
        static string Header(HttpResponseMessage r, string name) =>
            r.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : "-";

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        static string Field(JsonElement root, string name) =>
            root.TryGetProperty(name, out var value) ? value.ToString() : "-";

        var visible = string.Join(
            "|",
            ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture),
            Header(response, "X-RateLimit-Limit"),
            Header(response, "X-RateLimit-Remaining"),
            Field(body.RootElement, "title"),
            Field(body.RootElement, "detail"),
            Field(body.RootElement, "message"));
        var retryAfter = response.Headers.RetryAfter?.Delta is { } delta ? (int?)delta.TotalSeconds : null;
        return (visible, retryAfter);
    }

    private static async Task<Guid> SeedVerifiedUserAsync(WebApplicationFactory<Program> factory, string email)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var user = User.CreateWithEmail(email, hasher.Hash(Password), "Rate", "Limit");
        user.VerifyEmail(email);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private static async Task<int> CountResetTokensAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Set<PasswordResetToken>().CountAsync(x => x.UserId == userId);
    }

    private async Task<List<string>> ReadBucketsAsync()
    {
        await using var connection = new NpgsqlConnection(_factory.MigratorConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT policy_id || ' ' || bucket_key FROM rate_limit_buckets", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }
}
