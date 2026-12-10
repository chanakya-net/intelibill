using ErrorOr;

namespace Intelibill.Licensing.Application.Entitlements;

public sealed class AcknowledgeEntitlementSnapshotCommandHandler(IEntitlementMerchantEvents events)
{
    public Task<ErrorOr<Success>> Handle(AcknowledgeEntitlementSnapshotCommand message, CancellationToken ct)
    {
        var (acknowledgement, body, proof) = message;
        return events.AcknowledgeAsync(acknowledgement, body, proof, ct);
    }
}
