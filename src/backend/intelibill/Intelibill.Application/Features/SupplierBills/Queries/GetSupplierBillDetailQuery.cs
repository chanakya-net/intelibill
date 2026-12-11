using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.SupplierBills.Services;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.SupplierBills.Queries;

public sealed record GetSupplierBillDetailQuery(Guid Actor, Guid Shop, Guid Id);

public sealed class GetSupplierBillDetailQueryHandler(IShopRepository shops, ISupplierBillRepository bills)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<SupplierBillDto>> HandleAsync(GetSupplierBillDetailQuery query, CancellationToken ct)
    {
        if (await shops.VerifyAsync(query.Actor, query.Shop, ct) is { } denied)
        {
            return denied;
        }

        var bill = await bills.GetDetailAsync(query.Shop, query.Id, ct);
        return bill is null ? Errors.SupplierBill.NotFound : new SupplierBillDto(bill);
    }
#pragma warning restore CA1062
}
