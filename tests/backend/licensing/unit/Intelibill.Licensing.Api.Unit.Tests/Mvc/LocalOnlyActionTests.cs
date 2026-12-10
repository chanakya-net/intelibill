using System.Net;
using Intelibill.Licensing.Api.Mvc;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;

namespace Intelibill.Licensing.Api.Unit.Tests.Mvc;

/// <summary>Two actions on one controller, one of them only for Development and Testing.</summary>
// MVC actions are instance methods.
#pragma warning disable CA1822
[Route("local-only")]
public sealed class LocalOnlyProbeController : ControllerBase
{
    [HttpPost("everywhere")]
    public IResult Everywhere() => Results.Ok();

    [LocalOnly]
    [HttpPost("local")]
    public IResult Local() => Results.Ok();
}
#pragma warning restore CA1822

/// <summary>
/// A <see cref="LocalOnlyAttribute"/> action exists in Development and Testing, and elsewhere answers exactly as a path
/// that was never mapped, as a Minimal API route mapped under an environment check did.
/// </summary>
public sealed class LocalOnlyActionTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public async Task A_local_only_action_answers_in_development_and_testing(string environment)
    {
        await using var host = await ProbeHosts.StartAsync(environment: environment);
        using var client = host.GetTestClient();

        using var local = await client.PostAsync(new Uri("/local-only/local", UriKind.Relative), null);
        using var everywhere = await client.PostAsync(new Uri("/local-only/everywhere", UriKind.Relative), null);

        Assert.Equal(HttpStatusCode.OK, local.StatusCode);
        Assert.Equal(HttpStatusCode.OK, everywhere.StatusCode);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task A_local_only_action_is_unmapped_elsewhere(string environment)
    {
        await using var host = await ProbeHosts.StartAsync(environment: environment);
        using var client = host.GetTestClient();

        using var local = await client.PostAsync(new Uri("/local-only/local", UriKind.Relative), null);
        using var unmapped = await client.PostAsync(new Uri("/local-only/never-mapped", UriKind.Relative), null);
        using var everywhere = await client.PostAsync(new Uri("/local-only/everywhere", UriKind.Relative), null);

        Assert.Equal(HttpStatusCode.NotFound, local.StatusCode);
        Assert.Equal(unmapped.StatusCode, local.StatusCode);
        Assert.Equal(unmapped.Content.Headers.ContentType, local.Content.Headers.ContentType);
        Assert.Equal(await unmapped.Content.ReadAsStringAsync(), await local.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, everywhere.StatusCode);
    }
}
