using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// A request the pipeline or the controller refuses never reaches the message bus: authentication, the provider
/// policy, the console gate, the session check and binding all answer before any dispatch, as they answered before
/// any handler ran behind Minimal API.
/// </summary>
public sealed class RefusedRequestsNeverDispatchTests
{
    public static TheoryData<string, string, string, HttpStatusCode> Refusals => new()
    {
        { "anonymous", "", "", HttpStatusCode.Unauthorized },
        { "without the provider policy", ClaimsOnlyProviderSession.WithoutBusinessClaim, "", HttpStatusCode.Forbidden },
        { "without session claims", ClaimsOnlyProviderSession.WithoutSessionClaims, "", HttpStatusCode.Unauthorized },
        { "with a cursor that does not bind", ClaimsOnlyProviderSession.UnknownSession, "?after=abc", HttpStatusCode.BadRequest },
        { "with a repeated cursor", ClaimsOnlyProviderSession.UnknownSession,
            $"?after={Guid.NewGuid():D}&after={Guid.NewGuid():D}", HttpStatusCode.BadRequest },
    };

#pragma warning disable CA1062 // An explicit null guard on session would change exception behavior.
    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_refused_request_is_answered_without_dispatch(string caller, string session, string query,
        HttpStatusCode expected)
    {
        var bus = RecordingBus.Create();
        await using var api = DispatchHosts.Licensing(services => services.AddScoped(_ => bus));
        using var client = AuditHistoryTests.RawClient(api);

        using var request = DispatchHosts.ReadStatus(session, query);
        using var response = await client.SendAsync(request);

        Assert.True(expected == response.StatusCode, $"{caller}: {response.StatusCode}");
        Assert.Empty(RecordingBus.Calls(bus));
    }
#pragma warning restore CA1062

    [Fact]
    public async Task A_request_that_passes_every_check_is_dispatched_once()
    {
        var bus = RecordingBus.Create();
        await using var api = DispatchHosts.Licensing(services => services.AddScoped(_ => bus));
        using var client = AuditHistoryTests.RawClient(api);

        using var request = DispatchHosts.ReadStatus(ClaimsOnlyProviderSession.UnknownSession);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(["InvokeAsync"], RecordingBus.Calls(bus));
    }

    [Fact]
    public async Task A_request_outside_the_console_gate_is_answered_without_dispatch()
    {
        var bus = RecordingBus.Create();
        await using var api = DispatchHosts.Licensing(services => services.AddScoped(_ => bus), new Dictionary<string, string?>
        {
            ["AdminConsole:PrivateOrigin"] = "https://admin-private.licensing.test",
            ["AdminConsole:PublicOrigin"] = "https://admin.licensing.test",
        });
        using var client = AuditHistoryTests.RawClient(api);

        using var request = DispatchHosts.ReadStatus(ClaimsOnlyProviderSession.UnknownSession);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("Admin.AccessDenied", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(RecordingBus.Calls(bus));
    }

    /// <summary>An <see cref="IMessageBus"/> that records each call and then fails it.</summary>
    public class RecordingBus : DispatchProxy
    {
        private readonly ConcurrentQueue<string> _calls = new();

        internal static IMessageBus Create() => DispatchProxy.Create<IMessageBus, RecordingBus>();

        internal static IReadOnlyCollection<string> Calls(IMessageBus bus) => ((RecordingBus)(object)bus)._calls;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            _calls.Enqueue(targetMethod?.Name ?? "?");
            throw new InvalidOperationException("The recording bus never dispatches.");
        }
    }
}
