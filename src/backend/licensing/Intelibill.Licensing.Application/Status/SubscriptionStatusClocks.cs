namespace Intelibill.Licensing.Application.Status;

/// <summary>
/// The clocks a provider status read uses: <see cref="Status"/> evaluates status (the keyed status clock) and
/// <see cref="Session"/> checks the provider session (the application clock). A dispatched handler takes them as this
/// one registered service, never as <see cref="TimeProvider"/> parameters: Wolverine builds a handler itself and
/// resolves an unkeyed <see cref="TimeProvider"/> parameter to the last one registered, keyed or not.
/// </summary>
public sealed record SubscriptionStatusClocks(TimeProvider Status, TimeProvider Session);
