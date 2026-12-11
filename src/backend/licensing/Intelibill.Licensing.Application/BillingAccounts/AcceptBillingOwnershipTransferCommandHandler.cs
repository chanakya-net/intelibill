using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Accepts an ownership transfer once its prospective owner accepts the current responsibility policy.</summary>
public sealed class AcceptBillingOwnershipTransferCommandHandler(
    IBillingDelegationAccess access,
    IBillingOwnershipTransferStore store)
{
    public Task<ErrorOr<BillingOwnershipOutcomeV1>> Handle(AcceptBillingOwnershipTransferCommand message, CancellationToken ct)
    {
        var (proof, transfer, request) = message;
        return request.OperationKey == Guid.Empty || request.ExpectedVersion < 1 || !request.AcceptResponsibility
            || request.ResponsibilityPolicyVersion != BillingOwnershipTransfersV1.Policy
            ? Task.FromResult<ErrorOr<BillingOwnershipOutcomeV1>>(Errors.Billing.OwnershipTransferInvalid)
            : access.ExecuteAsync(proof, (scope, token) => store.AcceptAsync(scope, proof, transfer, request, token), ct);
    }
}
