using ErrorOr;

namespace Intelibill.Licensing.Application.Entitlements;

public sealed class ReconcileEntitlementSnapshotCommandHandler(IEntitlementMerchantEvents events)
{
    public Task<ErrorOr<Success>> Handle(ReconcileEntitlementSnapshotCommand message, CancellationToken ct)
    {
        var (reconciliation, body, proof) = message;
        return events.ReconcileAsync(reconciliation, body, proof, ct);
    }
}
