using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Common.Posting;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Inventory.DTOs;
using Intelibill.Application.Features.Inventory.Services;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Wolverine;

namespace Intelibill.Application.Features.Inventory.Commands.UpdateBatchPrices;

/// <summary>
/// Revises a batch's retail prices and lot details in place.
/// </summary>
/// <remarks>
/// The batch keeps its identity, quantity, cost and supplier, so its receipt payable, its stock and
/// every sale already made from it (and their returns) are untouched. A price change appends a
/// <see cref="Domain.Entities.BatchPriceRevision"/>. The edit is checked against
/// <c>ExpectedVersion</c> even when no quantity moves: two editors of one version cannot both win.
/// </remarks>
public sealed class UpdateBatchPricesCommandHandler(
    IUserRepository userRepository,
    IInventoryBatchRepository inventoryBatchRepository,
    IItemRepository itemRepository,
    IShopRepository shopRepository,
    IBatchRetailTermsReviser retailTermsReviser,
    IUnitOfWork unitOfWork,
    IMessageBus messageBus,
    IExpiryPolicyFence expiryFence,
    IShopLicenceFence licenceFence,
    ILiveSessionAuthority authority)
{
    private static readonly UpdateBatchPricesCommandValidator Validator = new();

#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<BatchPriceUpdateResultDto>> HandleAsync(
        UpdateBatchPricesCommand command,
        CancellationToken cancellationToken)
    {
        var validation = Validator.Validate(command);
        if (!validation.IsValid)
        {
            return validation.Errors
                .Select(e => Error.Validation(e.ErrorCode, e.ErrorMessage))
                .ToList();
        }

        var actor = await userRepository.GetByIdWithDetailsAsync(command.ActorUserId, cancellationToken);
        if (actor is null)
        {
            return Errors.Auth.UserNotFound;
        }

        var actorMembership = actor.ShopMemberships.FirstOrDefault(sm => sm.ShopId == command.ActiveShopId);
        if (actorMembership is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (actorMembership.Role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Inventory.UserIsNotOwnerOrManager;
        }

        InventoryBatchPricingChangedDomainEvent? pricingChanged = null;
        var result = await PostingTransaction.RunAsync<BatchPriceUpdateResultDto>(
            unitOfWork,
            ct => RevisePricesAsync(command, changed => pricingChanged = changed, ct),
            cancellationToken);
        if (!result.IsError && pricingChanged is not null)
        {
            await messageBus.PublishAsync(pricingChanged);
        }

        return result;
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<BatchPriceUpdateResultDto>> RevisePricesAsync(
        UpdateBatchPricesCommand command,
        Action<InventoryBatchPricingChangedDomainEvent> onPricingChanged,
        CancellationToken ct)
    {
        var licence = await licenceFence.EnterForSessionAsync(authority, command.Session, command.ActorUserId,
            command.ActiveShopId, LicenceAction.OperationalCapacity, ct);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (licence.Value.SuspensionDenial() is { } suspension)
        {
            return suspension;
        }

        var expiryLock = await expiryFence.AcquireAsync(command.ActiveShopId, true, ct);
        if (expiryLock.IsError)
        {
            return expiryLock.Errors;
        }

        var current = await LoadRevisionTargetAsync(command, licence.Value, ct);
        if (current.IsError)
        {
            return current.Errors;
        }

        var (shop, batch) = current.Value;
        var (targetTaxRate, targetTaxIncluded, gstChanged) = ResolveTaxTerms(shop, batch, command);

        // Lock the parent item before mutating the batch to preserve the global items -> inventory_batches
        // lock order shared with SingleSellableGstApprovalService.
        Domain.Entities.Item? parentItemToInvalidate = null;
        if (gstChanged && shop.GstConversionRevision.HasValue)
        {
            parentItemToInvalidate = await itemRepository.LockForEditAsync(command.ActiveShopId, batch.ItemId, ct);
        }

        var revision = await retailTermsReviser.ReviseAsync(
            batch,
            BuildRetailTerms(command, batch, targetTaxRate, targetTaxIncluded),
            command.Reason,
            command.ActorUserId,
            ct);
        if (revision.IsError)
        {
            return revision.Errors;
        }

        if (parentItemToInvalidate is not null)
        {
            parentItemToInvalidate.ClearSalesGstApproval();
            itemRepository.Update(parentItemToInvalidate);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (unitOfWork.IsConcurrencyConflict(ex))
        {
            return Errors.Inventory.BatchVersionConflict;
        }

        if (revision.Value.PricingChanged)
        {
            onPricingChanged(new InventoryBatchPricingChangedDomainEvent(command.ActiveShopId, batch.ItemId, batch.Id));
        }

        return new BatchPriceUpdateResultDto(batch.Id, batch.Version, revision.Value.PriceRevision?.Id);
    }

    private static (decimal Rate, bool Included, bool Changed) ResolveTaxTerms(
        Domain.Entities.Shop shop,
        Domain.Entities.InventoryBatch batch,
        UpdateBatchPricesCommand command)
    {
        var noGst = SalesGstPolicy.From(shop.TaxRegime) == SalesGstMode.NoGst;
        var targetTaxRate = noGst ? batch.TaxRatePercent : command.TaxRatePercent;
        var targetTaxIncluded = noGst ? batch.TaxIncluded : command.TaxIncluded;
        var gstChanged = !noGst
            && (batch.TaxRatePercent != targetTaxRate || batch.TaxIncluded != targetTaxIncluded);

        return (targetTaxRate, targetTaxIncluded, gstChanged);
    }

    private async Task<ErrorOr<(Domain.Entities.Shop Shop, Domain.Entities.InventoryBatch Batch)>> LoadRevisionTargetAsync(
        UpdateBatchPricesCommand command,
        ShopLicenceLease licence,
        CancellationToken ct)
    {
        var batch = await inventoryBatchRepository.GetByIdAsync(command.BatchId, ct);
        if (batch is null || batch.ShopId != command.ActiveShopId)
        {
            return Errors.Inventory.BatchNotFound;
        }

        if (batch.IsVoided)
        {
            return Errors.Inventory.BatchAlreadyVoided;
        }

        if (batch.Version != command.ExpectedVersion)
        {
            return Errors.Inventory.BatchVersionConflict;
        }

        if (licence.CurrentDecision().EnforcedDenial() is { } denial)
        {
            return denial;
        }

        var shop = await shopRepository.GetByIdAsync(command.ActiveShopId, ct);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        return (shop, batch);
    }

    private static BatchRetailTerms BuildRetailTerms(
        UpdateBatchPricesCommand command,
        Domain.Entities.InventoryBatch batch,
        decimal targetTaxRate,
        bool targetTaxIncluded) =>
        new BatchRetailTerms(
            command.BatchNumber ?? batch.BatchNumber,
            command.Mrp,
            command.SalesPrice,
            targetTaxRate,
            targetTaxIncluded,
            command.ExpiryDate,
            command.ManufacturingDate);
}
