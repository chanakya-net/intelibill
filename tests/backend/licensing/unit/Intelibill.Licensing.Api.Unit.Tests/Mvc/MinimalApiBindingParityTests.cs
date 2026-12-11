using System.Globalization;
using System.Net;
using System.Text;
using Intelibill.Licensing.Api.Mvc;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Intelibill.Licensing.Api.Unit.Tests.Mvc;

/// <summary>
/// Conversion rule 5: a licensing controller answers bad input exactly as the Minimal API endpoint it replaces. Each
/// case sends the same request to a Minimal API endpoint and to a controller action with the same parameters, in
/// one host with the licensing MVC setup, and compares status, content type and body.
/// </summary>
public partial class MinimalApiBindingParityTests : IAsyncLifetime
{
    private static readonly string[] Paths =
    [
        "guid", "guid-or-null", "int", "int-or-null", "int-or-default", "long", "long-or-null", "bool", "bool-or-null",
        "decimal", "decimal-or-null", "datetime", "datetime-or-null", "offset", "offset-or-null", "date", "date-or-null",
        "timespan", "timespan-or-null", "enum", "enum-or-null", "string", "string-or-null", "named",
    ];

    // Raw query strings: absent, empty, malformed, repeated, padded, and the forms each parser treats differently.
    private static readonly string[] Queries =
    [
        "", "?value=", "?value=abc", "?value=%20", "?other=1",
        "?value=00000000-0000-4000-8000-000000000001", "?value=%7B00000000-0000-4000-8000-000000000001%7D",
        "?value=00000000000040008000000000000001", "?value=%2000000000-0000-4000-8000-000000000001%20",
        "?value=00000000-0000-4000-8000-000000000001&value=00000000-0000-4000-8000-000000000001",
        "?v=00000000-0000-4000-8000-000000000001", "?v=abc", "?v=1&v=2",
        "?value=1", "?value=-1", "?value=%2B1", "?value=%201%20", "?value=0x10", "?value=1,000", "?value=1e3",
        "?value=1.5", "?value=1,000.5", "?value=2147483648", "?value=1&value=1", "?value=1&value=2",
        "?value=true", "?value=True", "?value=TRUE", "?value=yes", "?value=%20true%20",
        "?value=2026-11-14T12:00:00Z", "?value=2026-11-14T12:00:00%2B05:30", "?value=2026-11-14",
        "?value=2026-11-14T12:00:00", "?value=11/14/2026", "?value=14/11/2026", "?value=2026-11-14T12:00:00Z&value=x",
        "?value=00:01:00", "?value=1.02:03:04", "?value=90", "?value=1:2",
        "?value=Newest", "?value=newest", "?value=Oldest", "?value=0", "?value=42", "?value=Newest,Oldest",
        "?value=Newest&value=Oldest", "?value=a%20b", "?value=x&value=y",
    ];

    private WebApplication _host = null!;
    private HttpClient _client = null!;

    protected virtual string Environment => "Testing";

    public async ValueTask InitializeAsync()
    {
        _host = await ProbeHosts.StartAsync(map: BindingParityProbes.Map, environment: Environment);
        _client = _host.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _host.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task Query_values_bind_and_fail_as_in_a_minimal_api_endpoint()
    {
        var differences = new List<string>();
        foreach (var path in Paths)
        {
            foreach (var query in Queries)
            {
                differences.AddRange(await CompareAsync(HttpMethod.Get, path + query));
            }
        }

        Assert.True(differences.Count == 0, string.Join('\n', differences.Take(40)));
    }

    /// <summary>
    /// Both parse with the invariant culture, whatever the request's culture: under de-DE (comma decimals,
    /// day-first dates) every query still binds alike. The test server runs each request in the test's context, so
    /// the culture set here is the one the endpoint and the action run under.
    /// </summary>
    [Fact]
    public async Task Query_values_bind_alike_under_a_comma_decimal_culture()
    {
        var server = _host.GetTestServer();
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        var client = _client;
        server.PreserveExecutionContext = true;
        _client = server.CreateClient();
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            Assert.Equal("de-DE", await _client.GetStringAsync(new Uri("/minimal/culture", UriKind.Relative)));
            var differences = new List<string>();
            foreach (var path in Paths)
            {
                foreach (var query in Queries)
                {
                    differences.AddRange(await CompareAsync(HttpMethod.Get, path + query));
                }
            }

            Assert.True(differences.Count == 0, string.Join('\n', differences.Take(40)));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
            server.PreserveExecutionContext = false;
            _client.Dispose();
            _client = client;
        }
    }

    [Theory]
    [InlineData("route/00000000-0000-4000-8000-000000000001")]
    [InlineData("route/abc")]
    [InlineData("route/%7B00000000-0000-4000-8000-000000000001%7D")]
    [InlineData("route-and-query/00000000-0000-4000-8000-000000000001")]
    [InlineData("route-and-query/00000000-0000-4000-8000-000000000001?after=abc")]
    [InlineData("route-and-query/00000000-0000-4000-8000-000000000001?after=")]
    [InlineData("route-and-query/00000000-0000-4000-8000-000000000001?after=00000000-0000-4000-8000-000000000002")]
    [InlineData("route-and-query/malformed?after=abc")]
    public async Task Route_values_bind_and_fail_as_in_a_minimal_api_endpoint(string pathAndQuery)
    {
        Assert.Empty(await CompareAsync(HttpMethod.Get, pathAndQuery));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("7")]
    [InlineData("abc")]
    [InlineData("0x10")]
    public async Task Header_values_bind_and_fail_as_in_a_minimal_api_endpoint(string? header)
    {
        Assert.Empty(await CompareAsync(HttpMethod.Get, "header", configure: request =>
        {
            if (header is not null)
            {
                request.Headers.Add("X-Probe", header);
            }
        }));
    }

    [Theory]
    [InlineData("?value=abc")]
    [InlineData("?value=1&value=2")]
    [InlineData("?value=00000000-0000-4000-8000-000000000001")]
    public async Task An_anonymous_caller_is_refused_before_its_values_are_bound(string query)
    {
        var differences = await CompareAsync(HttpMethod.Get, "authorized" + query);

        Assert.Empty(differences);
        using var response = await _client.GetAsync(new Uri("/mvc/authorized" + query, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("?value=abc", HttpStatusCode.BadRequest)]
    [InlineData("?value=00000000-0000-4000-8000-000000000001", HttpStatusCode.OK)]
    public async Task An_authenticated_caller_with_a_bad_value_is_refused_before_the_action(string query, HttpStatusCode expected)
    {
        Assert.Empty(await CompareAsync(HttpMethod.Get, "authorized" + query, configure: Authenticate));

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/mvc/authorized" + query, UriKind.Relative));
        Authenticate(request);
        using var response = await _client.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.BadRequest && Environment != "Development")
        {
            Assert.Null(response.Content.Headers.ContentType);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        }
    }

    [Theory]
    [InlineData("application/json", "{\"name\":\"a\",\"count\":2}")]
    [InlineData("application/json", "{}")]
    [InlineData("application/json", "{\"count\":99}")]
    [InlineData("application/json", "")]
    [InlineData("application/json", "{\"broken\":")]
    [InlineData("application/json", "null")]
    [InlineData("application/json", "{\"Name\":\"a\",\"count\":\"2\"}")]
    [InlineData("text/plain", "{}")]
    [InlineData(null, "{}")]
    public async Task Json_bodies_bind_and_fail_as_in_a_minimal_api_endpoint(string? mediaType, string body)
    {
        void Send(HttpRequestMessage request)
        {
            request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            if (mediaType is not null)
            {
                request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);
            }
        }

        Assert.Empty(await CompareAsync(HttpMethod.Post, "body", configure: Send));
        Assert.Empty(await CompareAsync(HttpMethod.Post, "authorized-body", configure: Send));
        Assert.Empty(await CompareAsync(HttpMethod.Post, "authorized-body", configure: request =>
        {
            Send(request);
            Authenticate(request);
        }));
    }

    /// <summary>
    /// A Minimal API body reads to the HTTP JSON options' depth (unset, so 64); MVC's own JSON options stop at 32, and
    /// MVC refuses to record an error whose path is deeper than 32 with a 500. Licensing raises both, so a body
    /// between the two reads alike, and a body past 64 or with a bad value deep inside fails alike.
    /// </summary>
    [Theory]
    [InlineData(32, "{}")]
    [InlineData(33, "{}")]
    [InlineData(63, "{}")]
    [InlineData(64, "{}")]
    [InlineData(65, "{}")]
    [InlineData(40, "5")]
    [InlineData(64, "5")]
    [InlineData(64, "[]")]
    public async Task Json_bodies_read_to_the_minimal_api_depth(int depth, string innermost)
    {
        var body = string.Concat(Enumerable.Repeat("{\"inner\":", depth - 1)) + innermost + new string('}', depth - 1);

        Assert.Empty(await CompareAsync(HttpMethod.Post, "nested-body", configure: request =>
            request.Content = new StringContent(body, Encoding.UTF8, "application/json")));
    }

    [Fact]
    public void Controllers_read_no_form_values_and_skip_model_validation()
    {
        var options = _host.Services.GetRequiredService<IOptions<MvcOptions>>().Value;

        Assert.DoesNotContain(options.ValueProviderFactories, factory => factory is FormValueProviderFactory
            or JQueryFormValueProviderFactory or FormFileValueProviderFactory);
        Assert.IsType<MinimalApiValueBinderProvider>(options.ModelBinderProviders[0]);
        Assert.Contains(options.Filters, filter => filter is TypeFilterAttribute { ImplementationType: var type }
            && type == typeof(MinimalApiBindingParityFilter));
        Assert.IsType<SkipModelValidation>(
            _host.Services.GetRequiredService<Microsoft.AspNetCore.Mvc.ModelBinding.Validation.IObjectModelValidator>());
    }

    [System.Text.RegularExpressions.GeneratedRegex("\"traceId\":\"[^\"]*\"")]
    private static partial System.Text.RegularExpressions.Regex TraceId();

    private static void Authenticate(HttpRequestMessage request) => request.Headers.Add(ProbeHosts.ProbeUserHeader, "1");

    private async Task<List<string>> CompareAsync(HttpMethod method, string pathAndQuery,
        Action<HttpRequestMessage>? configure = null)
    {
        var minimal = await SendAsync(method, "/minimal/" + pathAndQuery, configure);
        var mvc = await SendAsync(method, "/mvc/" + pathAndQuery, configure);
        return minimal == mvc ? [] : [$"{method} {pathAndQuery}: minimal {minimal} | mvc {mvc}"];
    }

    private async Task<string> SendAsync(HttpMethod method, string pathAndQuery, Action<HttpRequestMessage>? configure)
    {
        using var request = new HttpRequestMessage(method, new Uri(pathAndQuery, UriKind.Relative));
        configure?.Invoke(request);
        using var response = await _client.SendAsync(request);
        var body = TraceId().Replace(await response.Content.ReadAsStringAsync(), "\"traceId\":\"{traceId}\"");
        return $"{(int)response.StatusCode} [{response.Content.Headers.ContentType}] {body}";
    }
}

/// <summary>
/// In Development a Minimal API endpoint throws <c>BadHttpRequestException</c> for bad input instead of answering
/// 400 itself, so the safe error middleware answers; controllers must do the same there.
/// </summary>
public sealed class MinimalApiBindingParityInDevelopmentTests : MinimalApiBindingParityTests
{
    protected override string Environment => "Development";
}
