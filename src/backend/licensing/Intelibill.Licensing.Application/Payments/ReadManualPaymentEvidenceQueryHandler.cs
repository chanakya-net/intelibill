using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Reads the protected evidence of one of an order's manual payment receipts under live payment authority.</summary>
public sealed class ReadManualPaymentEvidenceQueryHandler(IManualPaymentStore store, IManualPaymentEvidence evidence)
{
    public Task<ErrorOr<ManualPaymentEvidenceDetails>> Handle(ReadManualPaymentEvidenceQuery message, CancellationToken ct)
    {
        var (caller, account, order, receipt) = message;
        return store.InManualScopeAsync<ManualPaymentEvidenceDetails>(caller, (account, order), true, false,
            async (_, token) =>
            {
                var stored = await store.FindManualAsync(account, receipt, false, token);
                return stored?.OrderId == order ? evidence.Read(account, stored) : Errors.ManualPayment.OperationNotFound;
            }, ct);
    }
}
