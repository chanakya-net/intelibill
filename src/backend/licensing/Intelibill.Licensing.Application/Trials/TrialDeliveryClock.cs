namespace Intelibill.Licensing.Application.Trials;

/// <summary>
/// The clock shop trials evaluate against: the keyed trial delivery clock, which only a test host replaces. A
/// dispatched handler takes it as this registered service, never as a <see cref="TimeProvider"/> parameter: Wolverine
/// builds a handler itself and resolves an unkeyed <see cref="TimeProvider"/> to the last one registered, keyed or not.
/// </summary>
public sealed record TrialDeliveryClock(TimeProvider Time);
