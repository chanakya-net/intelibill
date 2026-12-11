using ErrorOr;
using FluentValidation;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Audit.Commands.RebuildAuditTable;

public sealed record RebuildAuditTableCommand(
    Guid? ShopId,
    DateOnly FromUtcDay,
    DateOnly ToUtcDay,
    Guid? ActorUserId = null);

public sealed class RebuildAuditTableCommandValidator : AbstractValidator<RebuildAuditTableCommand>
{
    public const int MaxRebuildDays = 8;

    public RebuildAuditTableCommandValidator()
    {
        RuleFor(x => x)
            .Must(x => x.FromUtcDay <= x.ToUtcDay)
            .WithErrorCode(Errors.Audit.InvalidDateRange.Code)
            .WithMessage(Errors.Audit.InvalidDateRange.Description);

        RuleFor(x => x)
            .Must(x => (x.ToUtcDay.DayNumber - x.FromUtcDay.DayNumber) < MaxRebuildDays)
            .WithErrorCode(Errors.Audit.WindowExceeded.Code)
            .WithMessage(Errors.Audit.WindowExceeded.Description);

        RuleFor(x => x.ShopId)
            .NotEmpty()
            .When(x => x.ActorUserId.HasValue);
    }
}

public sealed class RebuildAuditTableCommandHandler(
    IShopRepository shopRepository,
    IAuditTableRebuilder rebuilder,
    IAuditReadConfiguration readConfig)
{
#pragma warning disable CA1062 // An explicit null guard on command would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<AuditTableRebuildResult>> HandleAsync(
        RebuildAuditTableCommand command,
        CancellationToken cancellationToken)
    {
        if (command.ActorUserId.HasValue)
        {
            var shopId = command.ShopId ?? Guid.Empty;
            var role = await shopRepository.GetActiveRoleAsync(command.ActorUserId.Value, shopId, cancellationToken);
            if (role is null)
            {
                return Errors.Shop.MembershipNotFound;
            }

            if (role != ShopRole.Owner)
            {
                return Errors.Audit.OwnerOnly;
            }
        }

        if (!readConfig.IsArchiveEnabled)
        {
            return Errors.Audit.ArchiveNotConfigured;
        }

        return await rebuilder.RebuildAsync(
            command.ShopId,
            command.FromUtcDay,
            command.ToUtcDay,
            cancellationToken);
    }
#pragma warning restore CA1062
}
