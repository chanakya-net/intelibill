using ErrorOr;

namespace Intelibill.Licensing.Application.Entitlements;

public sealed class RecordCoverageSlotConsentCommandHandler(IEntitlementMerchantEvents events)
{
    public Task<ErrorOr<Success>> Handle(RecordCoverageSlotConsentCommand message, CancellationToken ct)
    {
        var (consent, body, proof) = message;
        return events.SlotConsentAsync(consent, body, proof, ct);
    }
}
