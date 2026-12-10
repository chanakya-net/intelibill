using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>
/// Licensing adds no Wolverine retry or error policy: a handler that throws runs once, and its exception reaches the
/// safe error middleware unchanged, so the answer is the one the same exception thrown by a Minimal API endpoint gets.
/// The real route's answers to a transient and a concurrency failure are pinned in the integration suite.
/// </summary>
public sealed partial class WolverineDispatchRunsOnceTests
{
    [Fact]
    public async Task A_failing_handler_runs_once_and_answers_as_the_same_exception_from_an_endpoint()
    {
        await using var host = await ProbeHosts.StartAsync(
            services: WolverineProbes.AddProbeMessaging,
            map: app => app.MapPost("/minimal/fail", IResult () =>
                throw new InvalidOperationException($"The store refused proof {WolverineProbes.Sentinel}.")));
        var client = host.GetTestClient();

        using var dispatched = await client.PostAsync(new Uri("/probe/fail", UriKind.Relative), null);
        using var direct = await client.PostAsync(new Uri("/minimal/fail", UriKind.Relative), null);

        Assert.Equal(1, host.Services.GetRequiredService<ProbeRecorder>().FailingCalls);
        Assert.Equal(HttpStatusCode.InternalServerError, dispatched.StatusCode);
        Assert.Equal(await DescribeAsync(direct), await DescribeAsync(dispatched));
    }

    private static async Task<string> DescribeAsync(HttpResponseMessage response) =>
        $"{(int)response.StatusCode} {response.Content.Headers.ContentType} {response.Headers.CacheControl} "
        + TraceId().Replace(await response.Content.ReadAsStringAsync(), "\"traceId\":\"{traceId}\"");

    [GeneratedRegex("\"traceId\":\"[^\"]*\"")]
    private static partial Regex TraceId();
}
