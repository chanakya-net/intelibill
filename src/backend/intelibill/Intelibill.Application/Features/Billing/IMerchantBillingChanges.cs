using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Application.Features.Billing;

public interface IMerchantBillingChanges
{
    Task<ErrorOr<BillingChangeStampsV1>> ReadStampsAsync(MerchantBillingCaller caller, Guid? account, CancellationToken ct);
}
