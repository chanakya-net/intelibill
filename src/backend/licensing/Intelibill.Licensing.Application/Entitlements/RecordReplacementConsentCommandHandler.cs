using ErrorOr;

namespace Intelibill.Licensing.Application.Entitlements;

public sealed class RecordReplacementConsentCommandHandler(IEntitlementMerchantEvents events)
{
    public Task<ErrorOr<Success>> Handle(RecordReplacementConsentCommand message, CancellationToken ct)
    {
        var (consent, body, proof) = message;
        return events.ReplacementConsentAsync(consent, body, proof, ct);
    }
}
