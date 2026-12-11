using System.Collections.Concurrent;
using Intelibill.Tests.Integration;

[assembly: AssemblyFixture(typeof(Intelibill.Licensing.Integration.Tests.LicensingSlotPoolFixture))]

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Assembly-level lifetime hook that disposes the process-wide warm host pools after all tests finish.
/// </summary>
public sealed class LicensingSlotPoolFixture : IAsyncLifetime
{
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => LicensingSlotPool.Shared.DisposeAsync();
}

/// <summary>
/// Process-wide pool of indexed execution slots (<c>0..Degree-1</c>). Each slot owns warm API hosts,
/// a lazily cloned merchant database, and per-slot PostgreSQL template copies so parallel tests across
/// classes and methods never contend on shared templates, merchant tables, or host startup.
/// </summary>
internal sealed class LicensingSlotPool : IAsyncDisposable
{
    internal static LicensingSlotPool Shared { get; } = new();

    private readonly IntegrationSlotPool _pool = new();
    private readonly LicensingExecutionSlot[] _slots =
    [
        .. Enumerable.Range(0, IntegrationParallelism.Degree)
            .Select(index => new LicensingExecutionSlot(index)),
    ];

    internal async ValueTask<LicensingSlotLease> AcquireAsync()
    {
        var lease = await _pool.AcquireAsync();
        return new LicensingSlotLease(_slots[lease.Index], lease);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var slot in _slots)
        {
            await slot.DisposeAsync();
        }
    }
}

internal sealed class LicensingExecutionSlot(int index) : IAsyncDisposable
{
    private readonly SemaphoreSlim _merchantLock = new(1, 1);
    private readonly ConcurrentDictionary<string, Lazy<Task>> _templates = new(StringComparer.Ordinal);
    private bool _merchantCreated;

    internal int Index { get; } = index;

    internal string MerchantDatabaseName { get; } = $"merchant_slot_{index}";

    internal LicensingClassHostPool HostPool { get; } = new();

    internal async Task EnsureMerchantDatabaseAsync(Func<string, Task> createAsync)
    {
        if (Volatile.Read(ref _merchantCreated))
        {
            return;
        }

        await _merchantLock.WaitAsync();
        try
        {
            if (_merchantCreated)
            {
                return;
            }

            await createAsync(MerchantDatabaseName);
            Volatile.Write(ref _merchantCreated, true);
        }
        finally
        {
            _merchantLock.Release();
        }
    }

    internal async Task<string> EnsureTemplateAsync(string masterTemplate, Func<string, Task> cloneAsync)
    {
        var slotTemplate = $"{masterTemplate}_s{Index}";
        var lazy = _templates.GetOrAdd(
            slotTemplate,
            _ => new Lazy<Task>(() => cloneAsync(slotTemplate)));
        await lazy.Value;
        return slotTemplate;
    }

    public async ValueTask DisposeAsync()
    {
        await HostPool.DisposeAsync();
        _merchantLock.Dispose();
    }
}

internal sealed class LicensingSlotLease : IDisposable
{
    private readonly IntegrationSlotPool.Lease? _lease;
    private int _disposed;

    internal static LicensingSlotLease Isolated { get; } = new();

    private LicensingSlotLease()
    {
    }

    internal LicensingSlotLease(LicensingExecutionSlot slot, IntegrationSlotPool.Lease lease)
    {
        Slot = slot;
        _lease = lease;
        NestedMerchantDatabaseName = lease.IsReused ? $"merchant_nested_{Guid.NewGuid():N}" : null;
    }

    internal LicensingExecutionSlot? Slot { get; }

    internal int Index => Slot?.Index ?? -1;

    internal bool IsIsolated => Slot is null;

    internal bool IsReused => _lease?.IsReused == true;

    internal string? NestedMerchantDatabaseName { get; }

    internal bool CanUseHostPool => !IsIsolated && !IsReused;

    internal LicensingClassHostPool HostPool => RequireSharedSlot().HostPool;

    internal LicensingExecutionSlot RequireSharedSlot() =>
        Slot ?? throw new InvalidOperationException("Operation requires a shared LicensingSlotLease.");

    public void Dispose()
    {
        if (_lease is null)
        {
            return;
        }

        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _lease.Dispose();
        }
    }
}
