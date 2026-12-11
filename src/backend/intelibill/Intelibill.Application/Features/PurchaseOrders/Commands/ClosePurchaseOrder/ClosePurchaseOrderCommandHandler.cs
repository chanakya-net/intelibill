using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.PurchaseOrders.DTOs;
using Intelibill.Application.Features.PurchaseOrders.Services;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.PurchaseOrders.Commands.ClosePurchaseOrder;

public sealed class ClosePurchaseOrderCommandHandler(
    IUserRepository userRepository,
    IPurchaseOrderRepository purchaseOrderRepository,
    IUnitOfWork unitOfWork,
    IShopLicenceFence licenceFence,
    ILiveSessionAuthority authority)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<PurchaseOrderDetailDto>> HandleAsync(
        ClosePurchaseOrderCommand command,
        CancellationToken cancellationToken)
    {
        var actor = await userRepository.GetByIdWithDetailsAsync(command.ActorUserId, cancellationToken);
        if (actor is null)
        {
            return Errors.Auth.UserNotFound;
        }

        var membership = actor.ShopMemberships.FirstOrDefault(sm => sm.ShopId == command.ActiveShopId);
        if (membership is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (membership.Role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.PurchaseOrder.UserCannotMutatePurchaseOrder;
        }

        return await PostingTransaction.RunAsync<PurchaseOrderDetailDto>(unitOfWork,
            ct => CompleteAsync(command, ct), cancellationToken);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<PurchaseOrderDetailDto>> CompleteAsync(
        ClosePurchaseOrderCommand command,
        CancellationToken cancellationToken)
    {
        var licence = await licenceFence.EnterForSessionAsync(authority, command.Session, command.ActorUserId,
            command.ActiveShopId, LicenceAction.SourceCorrection, cancellationToken);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (licence.Value.CurrentDecision().EnforcedDenial() is { } denial)
        {
            return denial;
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            return Errors.PurchaseOrder.CloseReasonRequired;
        }

        var po = await purchaseOrderRepository.GetReceiptDetailForUpdateAsync(
            command.ActiveShopId,
            command.PurchaseOrderId,
            cancellationToken);

        if (po is null)
        {
            return Errors.PurchaseOrder.NotFound;
        }

        if (licence.Value.CurrentDecision().ExistingSourceDenial(po.CreatedAt) is { } sourceDenial)
        {
            return sourceDenial;
        }

        if (po.Status != PurchaseOrderStatus.PartiallyReceived)
        {
            return Errors.PurchaseOrder.CannotCloseInvalidStatus;
        }

        po.Close(command.ActorUserId, command.Reason, DateTimeOffset.UtcNow);
        purchaseOrderRepository.Update(po);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return PurchaseOrderDtoMapper.ToDetail(po);
    }
}
