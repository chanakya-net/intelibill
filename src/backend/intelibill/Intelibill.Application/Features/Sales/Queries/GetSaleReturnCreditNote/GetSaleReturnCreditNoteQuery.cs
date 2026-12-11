using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Sales.Queries.GetSaleReturnCreditNote;

public sealed record GetSaleReturnCreditNoteQuery(
    Guid ShopId,
    Guid UserId,
    Guid SaleReturnId);

public sealed class GetSaleReturnCreditNoteQueryHandler(
    IUserRepository userRepository,
    IShopRepository shopRepository,
    ISaleReturnRepository saleReturnRepository)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<GstCreditNoteDocumentDto>> Handle(
        GetSaleReturnCreditNoteQuery query,
        CancellationToken cancellationToken)
    {
        var user = await userRepository.GetByIdAsync(query.UserId, cancellationToken);
        if (user is null)
        {
            return Errors.User.NotFound;
        }

        var shop = await shopRepository.GetByIdAsync(query.ShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var membership = await shopRepository.GetMembershipAsync(query.UserId, query.ShopId, cancellationToken);
        if (membership is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        var saleReturn = await saleReturnRepository.GetCreditNoteAsync(
            query.ShopId,
            query.SaleReturnId,
            cancellationToken);
        if (saleReturn is null)
        {
            return Errors.Sale.ReturnNotFound(query.SaleReturnId);
        }

        if (saleReturn.CreditNoteDocument is null || saleReturn.CreditNoteStatus is null)
        {
            return Errors.GstCreditNote.NotFound;
        }

        return new GstCreditNoteDocumentDto(
            saleReturn.Id,
            saleReturn.ReturnNumber,
            saleReturn.CreditNoteStatus.Value,
            saleReturn.VoidedAt,
            saleReturn.VoidReason,
            saleReturn.CreditNoteDocument);
    }
#pragma warning restore CA1062
}
