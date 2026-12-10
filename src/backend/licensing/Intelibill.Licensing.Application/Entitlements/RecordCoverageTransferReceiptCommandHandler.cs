using ErrorOr;

namespace Intelibill.Licensing.Application.Entitlements;

public sealed class RecordCoverageTransferReceiptCommandHandler(IEntitlementMerchantEvents events)
{
    public Task<ErrorOr<Success>> Handle(RecordCoverageTransferReceiptCommand message, CancellationToken ct)
    {
        var (receipt, body, proof) = message;
        return events.TransferReceiptAsync(receipt, body, proof, ct);
    }
}
