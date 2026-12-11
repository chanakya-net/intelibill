using System.Net;
using System.Reflection;
using System.Text.Json;
using Intelibill.Licensing.Application.Status;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// The account status read reaches its store once per request, whatever the store throws: no retry or error policy
/// sits between the route and the store. The exception reaches the provider boundary and the safe error middleware
/// unchanged, so the answers below are the ones the route gave before it dispatched through Wolverine.
/// </summary>
public sealed class AccountStatusFailuresRunOnceTests
{
    public static TheoryData<string, int, string, string> Failures => new()
    {
        { "transient", 503, "Bootstrap.StorageUnavailable", "Provider access storage is unavailable." },
        { "concurrency", 409, "Concurrency.Conflict", "The record was changed by another request. Reload it and try again." },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_store_failure_runs_once_and_answers_as_before(string failure, int status, string code, string title)
    {
        var store = ThrowingStatusStore.Create(failure == "transient"
            ? new NpgsqlException("fixture transient failure", new TimeoutException())
            : new DbUpdateConcurrencyException("fixture concurrency conflict"));
        await using var api = DispatchHosts.Licensing(services => services.AddScoped(_ => store));
        using var client = AuditHistoryTests.RawClient(api);

        using var request = DispatchHosts.ReadStatus(ClaimsOnlyProviderSession.UnknownSession);
        using var response = await client.SendAsync(request);
        var body = JsonElement.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(1, ((ThrowingStatusStore)(object)store).Calls);
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.Equal(title, body.GetProperty("title").GetString());
    }

    /// <summary>A status store whose every call counts and throws the given exception.</summary>
    public class ThrowingStatusStore : DispatchProxy
    {
        private Exception _failure = new InvalidOperationException("No failure configured.");
        private int _calls;

        internal int Calls => Volatile.Read(ref _calls);

        internal static ISubscriptionStatusStore Create(Exception failure)
        {
            var store = DispatchProxy.Create<ISubscriptionStatusStore, ThrowingStatusStore>();
            ((ThrowingStatusStore)(object)store)._failure = failure;
            return store;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Interlocked.Increment(ref _calls);
            throw _failure;
        }
    }
}
