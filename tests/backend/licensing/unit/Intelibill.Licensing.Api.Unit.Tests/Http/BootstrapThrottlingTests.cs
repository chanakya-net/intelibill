using System.Net;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;

namespace Intelibill.Licensing.Api.Unit.Tests.Http;

public sealed class BootstrapThrottlingTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    public static TheoryData<Error> ErrorsFromCatalogue =>
        new(Errors.Admin.Throttled, Errors.Bootstrap.Throttled, Errors.Mfa.Throttled(Now.AddSeconds(2)));

#pragma warning disable xUnit1044 // Preserve data provider shape and test discovery.
    [Theory]
    [MemberData(nameof(ErrorsFromCatalogue))]
    public async Task Throttling_uses_the_catalogue_code_and_title_and_rounds_retry_after_up(Error error)
#pragma warning restore xUnit1044
    {
        await using var host = await ProbeHosts.StartAsync(map: app => app.MapGet("/throttled",
            (HttpContext context) => BootstrapHttp.Throttled(context, Now.AddMilliseconds(1500), Now, error)));

        using var response = await host.GetTestClient().GetAsync(new Uri("/throttled", UriKind.Relative));

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(2), response.Headers.RetryAfter?.Delta);
        var problem = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(error.Code, problem.GetProperty("code").GetString());
        Assert.Equal(error.Description, problem.GetProperty("title").GetString());
    }
}
