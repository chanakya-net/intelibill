using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Records the Billing Owner's ownership transfer proposal once its request is complete and confirmed.</summary>
public sealed class IssueBillingOwnershipTransferCommandHandler(IBillingDelegationAccess access, IBillingOwnershipTransferStore store)
{
    public Task<ErrorOr<BillingOwnershipAcknowledgementV1>> Handle(IssueBillingOwnershipTransferCommand message,
        CancellationToken ct)
    {
        var (proof, account, request) = message;
        return request.OperationKey == Guid.Empty || request.ExpectedVersion < 1 || !request.ConfirmTransfer
            || !IsDigest(request.RequestSha256) || BillingOwnershipTransfersV1.NormalizeReason(request.Reason) is not { } reason
            ? Task.FromResult<ErrorOr<BillingOwnershipAcknowledgementV1>>(Errors.Billing.OwnershipTransferInvalid)
            : access.ExecuteAsync(proof, (_, token) => store.IssueAsync(proof, account, request with { Reason = reason }, token), ct);
    }

    private static bool IsDigest(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);
}
