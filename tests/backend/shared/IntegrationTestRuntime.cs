using System.Collections.Concurrent;
using Xunit.Sdk;
using Xunit.v3;

[assembly: Intelibill.Tests.Integration.SlotBoundParallelization]

namespace Intelibill.Tests.Integration;

/// <summary>
/// How many integration test slots run at the same time.
/// </summary>
/// <remarks>
/// Every running slot keeps an API host and a database busy, so the limit follows
/// the machine: one slot per processor, as many as its memory allows, never more
/// than eight. Past eight a developer machine gains nothing, because the database
/// container becomes the bottleneck. The memory allowance is what a running slot
/// was measured to cost the test host: about 5 GB when each host compiles its
/// Wolverine handlers at run time, about 1.5 GB with pre-generated handlers
/// (<see cref="PregeneratedHandlers"/>). A 4-processor, 16 GB CI runner therefore
/// runs four slots with pre-generated handlers and three without.
/// <c>INTEGRATION_TEST_PARALLELISM</c> overrides the number, and <c>1</c> restores a
/// strictly serial run.
/// </remarks>
internal static class IntegrationParallelism
{
    private const int Ceiling = 8;
    private const double GigabytesPerClassCompiling = 5;
    private const double GigabytesPerClassPregenerated = 1.5;

    public static int Degree { get; } =
        int.TryParse(Environment.GetEnvironmentVariable("INTEGRATION_TEST_PARALLELISM"), out var configured) && configured > 0
            ? configured
            : Math.Clamp(Math.Min(Environment.ProcessorCount, ClassesThatFitInMemory()), 1, Ceiling);

    private static int ClassesThatFitInMemory()
    {
        var gigabytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024d * 1024 * 1024);
        var perClass = PregeneratedHandlers.Enabled ? GigabytesPerClassPregenerated : GigabytesPerClassCompiling;
        return (int)(gigabytes / perClass);
    }
}

/// <summary>
/// Lets xUnit run exactly as many tests at once as there are slots.
/// </summary>
/// <remarks>
/// A test that xUnit starts without a free slot only queues for one, and its measured time and
/// any clock it read at construction grow stale while it waits. The licensing suite also keeps
/// warm hosts per slot, which a surplus of started tests spreads across slots and evicts.
/// <c>xunit.runner.json</c> must not set <c>maxParallelThreads</c>: runner configuration wins
/// over this attribute.
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class SlotBoundParallelizationAttribute : Attribute, IParallelizationAttribute
{
    public ParallelAlgorithm? GetAlgorithm() => null;

    public int? GetMaxThreads() => IntegrationParallelism.Degree;

    public ParallelMode? GetMode() => null;
}

/// <summary>
/// Leases one indexed execution slot (<c>0..Degree-1</c>) for the duration of a test so that
/// warm API hosts, per-slot PostgreSQL templates, and per-slot scratch databases can be reused
/// safely across parallel test methods and classes without contention. Nested acquisitions within
/// the same xUnit test reuse its active slot rather than blocking on a second permit.
/// </summary>
internal sealed class IntegrationSlotPool : IDisposable
{
    private readonly SemaphoreSlim _gate = new(IntegrationParallelism.Degree, IntegrationParallelism.Degree);
    private readonly ConcurrentStack<int> _free = new(Enumerable.Range(0, IntegrationParallelism.Degree));
    private readonly ConcurrentDictionary<string, ActiveSlot> _activeByTest = new(StringComparer.Ordinal);

    public async ValueTask<Lease> AcquireAsync()
    {
        var testId = Xunit.TestContext.Current?.Test?.UniqueID;
        if (testId is not null
            && _activeByTest.TryGetValue(testId, out var existing)
            && existing.TryAddRef())
        {
            return new Lease(this, existing, isReused: true);
        }

        await _gate.WaitAsync();
        if (!_free.TryPop(out var index))
        {
            _gate.Release();
            throw new InvalidOperationException("No free integration execution slot was available.");
        }

        var active = new ActiveSlot(index, testId);
        if (testId is not null)
        {
            _activeByTest[testId] = active;
        }

        return new Lease(this, active, isReused: false);
    }

    public void Dispose() => _gate.Dispose();

    private void Release(ActiveSlot active)
    {
        if (!active.ReleaseRef())
        {
            return;
        }

        if (active.TestId is not null)
        {
            _activeByTest.TryRemove(new KeyValuePair<string, ActiveSlot>(active.TestId, active));
        }

        _free.Push(active.Index);
        _gate.Release();
    }

    internal sealed class ActiveSlot(int index, string? testId)
    {
        private int _refCount = 1;

        public int Index { get; } = index;

        public string? TestId { get; } = testId;

        public bool TryAddRef()
        {
            while (true)
            {
                var current = Volatile.Read(ref _refCount);
                if (current <= 0)
                {
                    return false;
                }

                if (Interlocked.CompareExchange(ref _refCount, current + 1, current) == current)
                {
                    return true;
                }
            }
        }

        public bool ReleaseRef() => Interlocked.Decrement(ref _refCount) == 0;
    }

    internal sealed class Lease(IntegrationSlotPool pool, ActiveSlot active, bool isReused) : IDisposable
    {
        private int _released;

        public int Index => active.Index;

        public bool IsReused { get; } = isReused;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                pool.Release(active);
            }
        }
    }
}

/// <summary>
/// Whether the API under test loads pre-built Wolverine handler classes.
/// </summary>
/// <remarks>
/// Off unless <c>INTEGRATION_TEST_PREGENERATED_HANDLERS=1</c>. Only the script that
/// has just regenerated the handler code and rebuilt the API sets it, so the
/// pre-built classes can never be older than the handlers they wrap. A plain
/// <c>dotnet test</c> compiles handlers at run time, which is slower and always
/// current.
/// </remarks>
internal static class PregeneratedHandlers
{
    public static bool Enabled { get; } =
        Environment.GetEnvironmentVariable("INTEGRATION_TEST_PREGENERATED_HANDLERS") == "1";
}

/// <summary>
/// Database wait budgets for API hosts under test.
/// </summary>
/// <remarks>
/// Production gives a lock 3 s (<c>DatabaseLocks:Brief</c>) or 5 s (<c>DatabaseLocks:Standard</c>)
/// and the licensing connection 5 s per command. Concurrency tests queue several requests behind a
/// held lock and release it only once all of them wait. On a loaded runner the next request can take
/// longer than 3 s to reach the lock, so the first waiter gave up early and the test saw an outage
/// instead of contention. Tests that check the timeout itself build their own context, which keeps
/// the production defaults, or set <c>lock_timeout</c> explicitly.
/// </remarks>
internal static class TestDatabaseBudgets
{
    public static IReadOnlyDictionary<string, string?> Merchant { get; } = new Dictionary<string, string?>
    {
        ["DatabaseLocks:Brief"] = "00:00:20",
        ["DatabaseLocks:Standard"] = "00:00:25",
    };

    public static IReadOnlyDictionary<string, string?> Licensing { get; } = new Dictionary<string, string?>
    {
        ["DatabaseLocks:Brief"] = "00:00:20",
        ["DatabaseLocks:Standard"] = "00:00:25",
        // The command timeout must outlast the lock budget, or the command is cancelled first.
        ["LicensingDatabase:TimeoutSeconds"] = "30",
    };
}
