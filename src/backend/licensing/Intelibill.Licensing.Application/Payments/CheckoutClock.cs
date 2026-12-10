namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// The clock checkout orders and capacity changes price and expire against: the keyed checkout clock, which only a test
/// host replaces. A dispatched handler takes it as this registered service, never as a <see cref="TimeProvider"/>
/// parameter: Wolverine builds a handler itself and resolves an unkeyed <see cref="TimeProvider"/> to the last one
/// registered, keyed or not.
/// </summary>
public sealed record CheckoutClock(TimeProvider Time);
