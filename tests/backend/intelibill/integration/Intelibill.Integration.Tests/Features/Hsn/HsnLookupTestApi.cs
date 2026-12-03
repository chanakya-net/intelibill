using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests.Features.Hsn;

/// <summary>
/// What the HSN lookup test classes share. Nothing here is static state: each test class builds its own
/// <see cref="FakeHsnServiceState"/> and its own API host on the database its class fixture owns, so the
/// classes run side by side.
/// </summary>
internal static class HsnLookupTestApi
{
    /// <summary>An API host on the class fixture's database whose HSN finder is the given fake.</summary>
    public static ApiWebApplicationFactory CreateFactory(PostgreSqlTestFixture fixture, FakeHsnServiceState hsnState)
    {
        return new ApiWebApplicationFactory(
            fixture,
            services =>
            {
                services.AddSingleton(hsnState);
                services.AddHttpClient("HsnService")
                    .ConfigurePrimaryHttpMessageHandler(
                        sp => new FakeHsnHttpMessageHandler(sp.GetRequiredService<FakeHsnServiceState>()));
            });
    }

    public static HttpClient CreateClient(ApiWebApplicationFactory factory)
    {
        return factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
    }

    private static string UniqueEmail() => $"hsn-{Guid.NewGuid():N}@test.com";

    public static async Task<string> RegisterAsync(HttpClient client)
    {
        var response = await client.EnrollAsync(new
        {
            email = UniqueEmail(),
            password = "Pass123!Aa",
            firstName = "Test",
            lastName = "User",
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}"
        });

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    public static async Task<string> CreateShopAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name = $"Shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001"
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    public static HttpRequestMessage AuthedPost(string path, string token, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(body);
        return request;
    }
}

internal sealed class FakeHsnServiceState
{
    public const string SingleResultJson =
        """{"success":true,"data":[{"hsn_number":"30049069","gst_rate":"5%"}],"error":null}""";

    public int CallCount { get; set; }

    public Func<HttpRequestMessage, HttpResponseMessage> Responder { get; set; } =
        _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);

    public static HttpResponseMessage JsonOk(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}

internal sealed class FakeHsnHttpMessageHandler(FakeHsnServiceState state) : HttpMessageHandler
{
    private readonly FakeHsnServiceState _state = state;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _state.CallCount++;
        return Task.FromResult(_state.Responder(request));
    }
}
