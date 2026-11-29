namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CheckoutRecoveryTests
{
    internal static Task CaptureOriginalSessionAsync(SimulatorPurchaseFixture fixture, Guid attempt) =>
        LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO public.development_gateway_payments
                (provider_payment_reference, provider_order_reference, amount_paise, currency, state, captured_at)
            SELECT 'recovery_fixture', provider_order_reference, amount_paise, currency, 'Captured', created_at
            FROM public.development_gateway_sessions WHERE attempt_id = '{attempt:D}'
            """);
}
