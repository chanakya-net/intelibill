using ErrorOr;
using FluentValidation;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Shops.Setup;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.TallySettings;

public sealed class UpdateShopTallySettingsCommandValidator : AbstractValidator<UpdateShopTallySettingsCommand>
{
    public UpdateShopTallySettingsCommandValidator()
    {
        RuleFor(command => command.ExpectedVersion)
            .GreaterThanOrEqualTo(0);

        RuleFor(command => command.CompanyName)
            .Must(name => name is null || !ShopTallySettings.ContainsControlCharacter(name))
            .WithErrorCode(Errors.TallySettings.CompanyNameInvalid.Code)
            .WithMessage(Errors.TallySettings.CompanyNameInvalid.Description)
            .Must(name => name is null || name.Trim().Length <= ShopTallySettings.MaxCompanyNameLength)
            .WithErrorCode(Errors.TallySettings.CompanyNameTooLong.Code)
            .WithMessage(Errors.TallySettings.CompanyNameTooLong.Description);
    }
}

public sealed class UpdateShopTallySettingsCommandHandler(
    ShopSetupAccess access,
    IShopTallySettingsRepository repository,
    TimeProvider timeProvider)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<ShopTallySettingsDto>> HandleAsync(
        UpdateShopTallySettingsCommand command,
        CancellationToken ct)
    {
        if (command.ShopId != command.ActiveShopId || command.Session?.ActiveShopId != command.ShopId)
        {
            return Errors.Shop.MembershipNotFound;
        }

        return await access.WriteAsync(
            command.Session,
            command.ActorUserId,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            (_, lease, token) => WriteAsync(command, lease, token),
            ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<ShopTallySettingsDto>> WriteAsync(
        UpdateShopTallySettingsCommand command,
        ShopLicenceLease lease,
        CancellationToken ct)
    {
        var saved = await repository.GetAsync(command.ShopId, ct);
        if (ShopSetupAccess.Denial(lease.CurrentDecision(), allowSetup: true) is { } denial)
        {
            return denial;
        }

        var settings = saved ?? ShopTallySettings.Create(command.ShopId);
        if (command.ExpectedVersion != settings.Version)
        {
            return Errors.TallySettings.VersionConflict;
        }

        var now = timeProvider.GetUtcNow();
        // Keep the first response identical to the timestamp persisted by PostgreSQL.
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));

        var changed = settings.ChangeCompanyName(command.CompanyName, command.ActorUserId, now);
        if (changed.IsError)
        {
            return changed.Errors;
        }

        if (changed.Value && saved is null)
        {
            repository.Add(settings);
        }

        return ShopTallySettingsDto.From(command.ShopId, settings);
    }
}
