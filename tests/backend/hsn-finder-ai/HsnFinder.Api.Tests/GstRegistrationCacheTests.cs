using System.Net;
using System.Text.Json;
using HsnFinder.Api.Models.Responses;
using HsnFinder.Api.Services.Gst;

namespace HsnFinder.Api.Tests;

public sealed class GstRegistrationCacheTests
{
    [Fact]
    public void Store_RetainsAtMostOneHundredAndEvictsLeastRecentlyUsed()
    {
        using var cache = new GstRegistrationCache(new TestTimeProvider());
        for (var index = 0; index < 100; index++)
        {
            var gstin = $"GSTIN-{index}";
            cache.Store(Registration(gstin));
            Assert.Equal(gstin, cache.Find(gstin)?.Gstin);
        }

        Assert.NotNull(cache.Find("GSTIN-0"));
        cache.Store(Registration("GSTIN-100"));

        Assert.Null(cache.Find("GSTIN-1"));
        Assert.NotNull(cache.Find("GSTIN-0"));
        Assert.NotNull(cache.Find("GSTIN-100"));
    }

    [Fact]
    public void Store_FreesExpiredEntriesBeforeEvictingAValidRegistration()
    {
        var clock = new TestTimeProvider();
        using var cache = new GstRegistrationCache(clock);
        cache.Store(Registration("EXPIRES-FIRST"));

        clock.Now += TimeSpan.FromHours(1);
        for (var index = 0; index < 99; index++)
        {
            cache.Store(Registration($"STILL-VALID-{index}"));
        }

        clock.Now += TimeSpan.FromHours(22);
        Assert.NotNull(cache.Find("EXPIRES-FIRST"));
        clock.Now += TimeSpan.FromHours(1);
        cache.Store(Registration("NEW"));

        Assert.NotNull(cache.Find("STILL-VALID-0"));
        Assert.NotNull(cache.Find("NEW"));
        Assert.Null(cache.Find("EXPIRES-FIRST"));
    }

    [Fact]
    public void Find_DoesNotExtendTheLifetimeOfARegistration()
    {
        var clock = new TestTimeProvider();
        using var cache = new GstRegistrationCache(clock);
        cache.Store(Registration("GSTIN"));
        clock.Now += TimeSpan.FromHours(23);

        Assert.NotNull(cache.Find("GSTIN"));

        clock.Now += TimeSpan.FromHours(1);
        Assert.Null(cache.Find("GSTIN"));
    }

    [Fact]
    public async Task Lookup_ConcurrentRequestsShareTheSuccessfulProviderCall()
    {
        const string gstin = "27AAOCM9194L2ZF";
        var completion = new TaskCompletionSource<GstLookupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new WaitingProvider(completion.Task);
        using var cache = new GstRegistrationCache(new TestTimeProvider());
        var service = new GstLookupService(provider, cache);

        var first = service.LookupAsync(gstin, GstLookupMode.Default, CancellationToken.None);
        var second = service.LookupAsync(gstin, GstLookupMode.Default, CancellationToken.None);
        completion.SetResult(new GstLookupResult(HttpStatusCode.OK, Registration(gstin)));
        var results = await Task.WhenAll(first, second);

        Assert.All(results, result => Assert.Equal(gstin, result.Registration?.Gstin));
        Assert.Equal(1, provider.Calls);
    }

    private static GstRegistration Registration(string gstin) => new()
    {
        Gstin = gstin,
        Provider = "IndiaCos",
        SourceDetails = JsonSerializer.SerializeToElement(new { gstin })
    };

    private sealed class TestTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class WaitingProvider(Task<GstLookupResult> result) : IGstRegistrationProvider
    {
        public int Calls { get; private set; }

        public Task<GstLookupResult> LookupAsync(string gstin, GstLookupMode mode, CancellationToken cancellationToken)
        {
            Calls++;
            return result;
        }
    }
}
