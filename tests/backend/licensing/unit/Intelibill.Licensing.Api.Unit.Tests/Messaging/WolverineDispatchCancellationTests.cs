using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>
/// A dispatched handler gets exactly the token the controller passes and nothing else: no Wolverine execution
/// timeout cuts it off, <see cref="CancellationToken.None"/> stays uncancellable, and a client that leaves after the
/// commit point does not undo the write.
/// </summary>
public sealed class WolverineDispatchCancellationTests : IAsyncLifetime
{
    private WebApplication _host = null!; // Set in InitializeAsync, before any test runs.

    public async ValueTask InitializeAsync() =>
        _host = await ProbeHosts.StartAsync(services: WolverineProbes.AddProbeMessaging);

    public async ValueTask DisposeAsync()
    {
        _host.Services.GetRequiredService<ProbeRecorder>().ReleaseAll();
        await _host.DisposeAsync();
    }

    [Fact]
    public async Task A_handler_without_a_token_gets_one_that_cannot_fire_and_finishes_after_the_client_leaves()
    {
        var gate = await StartAndLeaveAsync("commit-without-token");

        Assert.False(await gate.Started.Task);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.False(gate.TokenFired.Task.IsCompleted);
        gate.Release.SetResult();
        await gate.Completed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(1, gate.Commits);
        Assert.False(gate.TokenFired.Task.IsCompleted);
    }

    [Fact]
    public async Task A_handler_given_the_request_token_sees_the_client_leave_and_still_completes_its_committed_write()
    {
        var gate = await StartAndLeaveAsync("commit-with-request-token");

        Assert.True(await gate.Started.Task);
        Assert.True(await gate.TokenFired.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        gate.Release.SetResult();
        await gate.Completed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(1, gate.Commits);
    }

    /// <summary>
    /// Wolverine's default execution timeout is 60 s and <c>InvokeAsync</c> takes a 5 s default timeout; neither
    /// applies to an inline (local) invocation. Both handlers run in one test so the suite waits about a minute once.
    /// </summary>
    [Fact]
    public async Task Handlers_slower_than_five_and_sixty_seconds_are_not_cut_off()
    {
        var client = _host.GetTestClient();
        client.Timeout = Timeout.InfiniteTimeSpan;

        var answers = await Task.WhenAll(
            client.GetStringAsync(new Uri("/probe/slow?milliseconds=6000", UriKind.Relative), TestContext.Current.CancellationToken),
            client.GetStringAsync(new Uri("/probe/slow?milliseconds=61000", UriKind.Relative), TestContext.Current.CancellationToken));

        Assert.All(answers, answer => Assert.Equal("\"finished\"", answer));
    }

    private async Task<ProbeRecorder.Gate> StartAndLeaveAsync(string route)
    {
        var id = Guid.NewGuid();
        var gate = _host.Services.GetRequiredService<ProbeRecorder>().For(id);
        using var leave = new CancellationTokenSource();
        // The test server's client answers only once the server does; what matters is that the request aborts.
        _ = _host.GetTestClient().PostAsync(new Uri($"/probe/{route}?id={id}", UriKind.Relative), null, leave.Token);
        await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await leave.CancelAsync();
        await gate.ClientLeft.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        return gate;
    }
}
