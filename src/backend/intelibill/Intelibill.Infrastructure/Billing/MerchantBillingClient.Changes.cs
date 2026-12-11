using ErrorOr;
using Intelibill.Application.Features.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Infrastructure.Billing;

internal sealed partial class MerchantBillingClient
{
    public Task<ErrorOr<BillingChangeStampsV1>> ReadStampsAsync(MerchantBillingCaller caller, Guid? account, CancellationToken ct) =>
        RunAsync<BillingChangeStampsV1>(
            caller,
            new(BillingChangeStampsV1.Action(account), HttpMethod.Get, BillingChangeStampsV1.Path(account),
            account, []), 512, async (response, token) =>
        {
            var answer = await ReadJsonAsync<BillingChangeStampsV1>(response, token);
            return answer is not null && (answer.Catalogue == "disabled" || Guid.TryParseExact(answer.Catalogue, "N", out _)) &&
                (account is null ? answer.Account is null && Guid.TryParseExact(answer.Memberships, "N", out _)
                    : answer.Memberships is null && Guid.TryParseExact(answer.Account, "N", out _))
                ? answer : Unavailable("InvalidResponseContract");
        }, ct);
}
