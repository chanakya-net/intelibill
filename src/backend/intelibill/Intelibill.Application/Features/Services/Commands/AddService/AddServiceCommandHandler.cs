using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Shops.GstApproval;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Services.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Services.Commands.AddService;

public sealed class AddServiceCommandHandler(
    IUserRepository userRepository,
    IServiceRepository serviceRepository,
    IShopRepository shopRepository,
    DefinitionCreationTransaction creation,
    TimeProvider clock,
    IGstFilingProfileReader? filingProfileReader = null,
    IBusinessClock? businessClock = null)
{
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<ServiceDto>> HandleAsync(AddServiceCommand command, CancellationToken cancellationToken)
    {
        var actor = await userRepository.GetByIdWithDetailsAsync(command.ActorUserId, cancellationToken);
        if (actor is null)
            return Errors.Auth.UserNotFound;

        var actorMembership = actor.ShopMemberships.FirstOrDefault(sm => sm.ShopId == command.ActiveShopId);
        if (actorMembership is null)
            return Errors.Shop.MembershipNotFound;

        if (actorMembership.Role is not (ShopRole.Owner or ShopRole.Manager))
            return Errors.Service.UserIsNotOwnerOrManager;

        return await creation.RunAsync<ServiceDto>(command.Session, (lease, ct) =>
            lease.Decision.EnforcedDenial() is { } denial
                ? Task.FromResult<ErrorOr<ServiceDto>>(denial)
                : AddDefinitionAsync(command, ct), cancellationToken);
    }

    private async Task<ErrorOr<ServiceDto>> AddDefinitionAsync(AddServiceCommand command, CancellationToken cancellationToken)
    {
        // The sequence row serializes shop-local creates. The name check sees the preceding commit.
        var code = await serviceRepository.GetNextCodeAsync(command.ActiveShopId, cancellationToken);
        var normalizedName = command.Name.Trim();
        if (await serviceRepository.GetByNameAsync(command.ActiveShopId, normalizedName, cancellationToken) is not null)
            return Errors.Service.NameAlreadyExists;

        if (await serviceRepository.GetByCodeAsync(command.ActiveShopId, code, cancellationToken) is not null)
            return Errors.Service.CodeAlreadyExists;

        var shop = await shopRepository.GetByIdAsync(command.ActiveShopId, cancellationToken);
        if (shop is null)
            return Errors.Shop.ShopNotFound;

        var noGst = SalesGstPolicy.From(shop.TaxRegime) == SalesGstMode.NoGst;

        var service = Service.Create(
            command.ActiveShopId,
            code,
            normalizedName,
            command.Description,
            command.Price,
            noGst ? null : command.HsnCode,
            noGst ? 0m : command.TaxRatePercent,
            !noGst && command.TaxIncluded,
            command.IsActive,
            command.ActorUserId,
            noGst ? GstSupplyClass.Taxable : command.SupplyClass);

        if (shop.GstConversionRevision is { } conversionRevision && !noGst)
        {
            var minHsnDigits = filingProfileReader is not null && businessClock is not null
                ? await GstGapRules.ResolveMinimumHsnDigitsAsync(shop, filingProfileReader, businessClock, cancellationToken)
                : shop.TaxRegime == TaxRegime.Regular ? (shop.EInvoiceStatus == EInvoiceStatus.Exempt ? 6 : 4) : (int?)null;
            if (!SingleSellableGstApprovalService.ValidateTaxRule(
                shop.TaxRegime,
                service.HsnCode,
                service.SupplyClass,
                service.TaxRatePercent,
                minHsnDigits).IsError)
            {
                service.ApproveSalesGst(conversionRevision, command.ActorUserId, clock.GetUtcNow());
            }
        }

        await serviceRepository.AddAsync(service, cancellationToken);

        return new ServiceDto(
            service.Id,
            service.Code,
            service.Name,
            service.Description,
            service.Price,
            service.HsnCode,
            service.TaxRatePercent,
            service.TaxIncluded,
            service.IsActive,
            service.SupplyClass);
    }
}
