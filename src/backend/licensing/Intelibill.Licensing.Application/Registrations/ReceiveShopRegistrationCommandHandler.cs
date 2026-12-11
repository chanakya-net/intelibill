using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Registrations;

public sealed class ReceiveShopRegistrationCommandHandler(IShopRegistrationInbox inbox)
{
    public async Task<ErrorOr<ShopRegistrationReceiptV1>> Handle(ReceiveShopRegistrationCommand message, CancellationToken ct)
    {
        var (shop, digest) = message;
        var receipt = await inbox.ReceiveAsync(shop, digest, ct);
        if (receipt is null)
        {
            return Errors.ShopRegistration.Conflict;
        }

        return receipt;
    }
}
