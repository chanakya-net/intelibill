using ErrorOr;

namespace Intelibill.Licensing.Application.Entitlements;

public sealed class RecordDeviceObservationCommandHandler(IEntitlementMerchantEvents events)
{
    public Task<ErrorOr<Success>> Handle(RecordDeviceObservationCommand message, CancellationToken ct)
    {
        var (observation, body, proof) = message;
        return events.ObserveDeviceAsync(observation, body, proof, ct);
    }
}
