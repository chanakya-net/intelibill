using ErrorOr;

namespace Intelibill.Licensing.Application.Entitlements;

public sealed class RecordCoverageExceptionConsentCommandHandler(IEntitlementMerchantEvents events)
{
    public Task<ErrorOr<Success>> Handle(RecordCoverageExceptionConsentCommand message, CancellationToken ct)
    {
        var (consent, body, proof) = message;
        return events.CoverageExceptionConsentAsync(consent, body, proof, ct);
    }
}
