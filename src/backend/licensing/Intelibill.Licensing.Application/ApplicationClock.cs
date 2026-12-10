namespace Intelibill.Licensing.Application;

/// <summary>
/// The application clock (unkeyed <see cref="TimeProvider"/>) as a dispatched handler takes it. Wolverine builds a
/// handler from its constructor and ignores service keys, so it would resolve a raw <see cref="TimeProvider"/> to the
/// last one registered, keyed or not; this wrapper is registered from the unkeyed one.
/// </summary>
public sealed record ApplicationClock(TimeProvider Time);
