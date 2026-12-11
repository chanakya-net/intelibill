using System.Collections.Concurrent;
using ErrorOr;
using Intelibill.Licensing.Api.Messaging;
using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>A failing handler's message carries <see cref="WolverineProbes.Sentinel"/> as a signed proof.</summary>
public sealed record FailingProbe(string SignedProof);

public sealed record SlowProbe(int Milliseconds);

public sealed record CommitProbe(Guid Id);

public sealed record ScopeProbe;

/// <summary>A successful message that carries <see cref="WolverineProbes.Sentinel"/> as a signed proof.</summary>
public sealed record EchoProbe(string SignedProof);

/// <summary>
/// A handler's answer that holds <see cref="WolverineProbes.Sentinel"/>, as an enrollment grant, a session grant or a reset
/// token does. It travels back through <c>InvokeAsync</c>, and a record prints every member.
/// </summary>
public sealed record EchoAnswer(string Secret);

/// <summary>A read the client abandons: the handler waits on its token until the request aborts.</summary>
public sealed record AbandonedProbe(Guid Id);

/// <summary>A request-scoped service; each scope gets a new id.</summary>
public sealed class ScopedProbe
{
    public Guid Id { get; } = Guid.NewGuid();
}

/// <summary>What the probe handlers saw, shared by the host and the test.</summary>
public sealed class ProbeRecorder
{
    private readonly ConcurrentDictionary<Guid, Gate> _gates = new();
    private int _failingCalls;

    public int FailingCalls => Volatile.Read(ref _failingCalls);

    public void RecordFailingCall() => Interlocked.Increment(ref _failingCalls);

    public Gate For(Guid id) => _gates.GetOrAdd(id, _ => new Gate());

    /// <summary>Lets every waiting handler finish, so a failed test does not hold its host's shutdown.</summary>
    public void ReleaseAll()
    {
        foreach (var gate in _gates.Values)
        {
            gate.Release.TrySetResult();
        }
    }

    public sealed class Gate
    {
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> TokenFired { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ClientLeft { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>What the controller got back from <c>InvokeAsync</c>: the value, or the exception type.</summary>
        public TaskCompletionSource<string> Answered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The status the response had when the pipeline finished with the request.</summary>
        public TaskCompletionSource<int> Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _commits;

        public int Commits => Volatile.Read(ref _commits);

        public void Commit() => Interlocked.Increment(ref _commits);
    }
}

public sealed class FailingProbeHandler(ProbeRecorder recorder)
{
#pragma warning disable CA1062 // An explicit null guard on probe would change exception behavior.
    public Task<ErrorOr<string>> Handle(FailingProbe probe)
    {
        recorder.RecordFailingCall();
        throw new InvalidOperationException($"The store refused proof {probe.SignedProof}.");
    }
#pragma warning restore CA1062
}

public sealed class SlowProbeHandler
{
#pragma warning disable CA1062 // An explicit null guard on probe would change exception behavior.
    public static async Task<ErrorOr<string>> Handle(SlowProbe probe, CancellationToken ct)
    {
        await Task.Delay(probe.Milliseconds, ct);
        return "finished";
    }
#pragma warning restore CA1062
}

/// <summary>
/// Signals that it started, waits for the test, records the write (the commit point), then finishes the rest of
/// its work whatever happens to the token, as a store does once its transaction has committed.
/// </summary>
public sealed class CommitProbeHandler(ProbeRecorder recorder)
{
#pragma warning disable CA1062 // An explicit null guard on probe would change exception behavior.
    public async Task<ErrorOr<string>> Handle(CommitProbe probe, CancellationToken ct)
    {
        var gate = recorder.For(probe.Id);
        await using var registration = ct.Register(() => gate.TokenFired.TrySetResult(true));
        gate.Started.SetResult(ct.CanBeCanceled);
        await gate.Release.Task;
        gate.Commit();
        await Task.Delay(50, CancellationToken.None);
        gate.Completed.SetResult();
        return "committed";
    }
#pragma warning restore CA1062
}

public sealed class EchoProbeHandler
{
#pragma warning disable CA1062 // An explicit null guard on probe would change exception behavior.
    public static ErrorOr<EchoAnswer> Handle(EchoProbe probe) => new EchoAnswer(probe.SignedProof);
#pragma warning restore CA1062
}

public sealed class AbandonedProbeHandler(ProbeRecorder recorder)
{
#pragma warning disable CA1062 // An explicit null guard on probe would change exception behavior.
    public async Task<ErrorOr<string>> Handle(AbandonedProbe probe, CancellationToken ct)
    {
        recorder.For(probe.Id).Started.TrySetResult(ct.CanBeCanceled);
        await Task.Delay(Timeout.Infinite, ct);
        return "never";
    }
#pragma warning restore CA1062
}

public sealed class ScopeProbeHandler(ScopedProbe scoped)
{
#pragma warning disable IDE0060 // Retain the parameter for caller and signature compatibility.
    public ErrorOr<Guid> Handle(ScopeProbe probe) => scoped.Id;
#pragma warning restore IDE0060
}

/// <summary>Dispatches each probe the way a licensing controller dispatches a route.</summary>
[Route("probe")]
public sealed class WolverineProbeController(IMessageBus bus, ProbeRecorder recorder) : ControllerBase
{
    [HttpPost("fail")]
    public async Task<IResult> FailAsync() =>
        Answer(await bus.InvokeAsync<ErrorOr<string>>(new FailingProbe(WolverineProbes.Sentinel), HttpContext.RequestAborted));

    [HttpGet("slow")]
    public async Task<IResult> SlowAsync([FromQuery] int milliseconds) =>
        Answer(await bus.InvokeAsync<ErrorOr<string>>(new SlowProbe(milliseconds), HttpContext.RequestAborted));

    [HttpPost("commit-with-request-token")]
    public async Task<IResult> CommitWithRequestTokenAsync([FromQuery] Guid id)
    {
        using var left = WatchClient(id);
        return Answer(await RecordAnswerAsync(id, bus.InvokeAsync<ErrorOr<string>>(new CommitProbe(id), HttpContext.RequestAborted)));
    }

    [HttpPost("commit-without-token")]
    public async Task<IResult> CommitWithoutTokenAsync([FromQuery] Guid id)
    {
        using var left = WatchClient(id);
        return Answer(await RecordAnswerAsync(id, bus.InvokeAsync<ErrorOr<string>>(new CommitProbe(id), CancellationToken.None)));
    }

    [HttpPost("echo")]
    public async Task<IResult> EchoAsync() =>
        Answer(await bus.InvokeAsync<ErrorOr<EchoAnswer>>(new EchoProbe(WolverineProbes.Sentinel), HttpContext.RequestAborted));

    [HttpGet("abandoned")]
    public async Task<IResult> AbandonedAsync([FromQuery] Guid id) =>
        Answer(await bus.InvokeAsync<ErrorOr<string>>(new AbandonedProbe(id), HttpContext.RequestAborted));

    [HttpGet("scope")]
    public async Task<IResult> ScopeAsync()
    {
        var controller = HttpContext.RequestServices.GetRequiredService<ScopedProbe>().Id;
        var handler = await bus.InvokeAsync<ErrorOr<Guid>>(new ScopeProbe(), HttpContext.RequestAborted);
        return Results.Json(new { controller, handler = handler.Value });
    }

    private async Task<ErrorOr<string>> RecordAnswerAsync(Guid id, Task<ErrorOr<string>> invocation)
    {
        try
        {
            var answer = await invocation;
            recorder.For(id).Answered.TrySetResult(answer.IsError ? "error" : answer.Value);
            return answer;
        }
        catch (Exception exception)
        {
            recorder.For(id).Answered.TrySetResult(exception.GetType().Name);
            throw;
        }
    }

    private CancellationTokenRegistration WatchClient(Guid id) =>
        HttpContext.RequestAborted.Register(() => recorder.For(id).ClientLeft.TrySetResult());

    private static IResult Answer<T>(ErrorOr<T> result) =>
        result.IsError ? Results.Problem(statusCode: 409) : Results.Json(result.Value);
}

internal static class WolverineProbes
{
    internal const string Sentinel = "SENTINEL-signed-proof-7f3c9a1e";

    /// <summary>Licensing's Wolverine setup with the probe handlers, compiled at run time in any environment.</summary>
    internal static void AddProbeMessaging(IServiceCollection services)
    {
        services.AddSingleton<ProbeRecorder>();
        services.AddScoped<ScopedProbe>();
        services.AddLicensingMessaging(typeof(WolverineProbes).Assembly, typeof(WolverineProbes).Assembly);
        services.CritterStackDefaults(options =>
        {
            options.Production.GeneratedCodeMode = TypeLoadMode.Dynamic;
            options.Production.AssertAllPreGeneratedTypesExist = false;
        });
    }
}
