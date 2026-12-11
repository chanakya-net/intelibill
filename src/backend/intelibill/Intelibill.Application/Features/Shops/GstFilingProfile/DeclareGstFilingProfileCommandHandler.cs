using ErrorOr;
using FluentValidation;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Normalization;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Shops.Setup;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;

namespace Intelibill.Application.Features.Shops.GstFilingProfile;

public sealed class DeclareGstFilingProfileCommandValidator : AbstractValidator<DeclareGstFilingProfileCommand>
{
    public DeclareGstFilingProfileCommandValidator()
    {
        RuleFor(command => command.FilingFrequency)
            .IsInEnum()
            .WithErrorCode(Errors.GstFilingProfile.FrequencyRequired.Code)
            .WithMessage(Errors.GstFilingProfile.FrequencyRequired.Description);

        RuleFor(command => command.TurnoverBand)
            .IsInEnum()
            .WithErrorCode(Errors.GstFilingProfile.TurnoverBandRequired.Code)
            .WithMessage(Errors.GstFilingProfile.TurnoverBandRequired.Description);

        RuleFor(command => command.ExpectedRevision)
            .GreaterThanOrEqualTo(0);

        RuleFor(command => command.Reason)
            .Must(IsValidReason)
            .WithErrorCode(Errors.GstFilingProfile.ReasonRequired.Code)
            .WithMessage(Errors.GstFilingProfile.ReasonRequired.Description);
    }

    private static bool IsValidReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return false;
        }

        var trimmed = reason.Trim();
        return trimmed.Length <= ShopGstFilingProfileRevision.MaxReasonLength
            && StorableText.IsStorable(trimmed);
    }
}

public sealed class DeclareGstFilingProfileCommandHandler(
    ShopSetupAccess access,
    IShopGstFilingProfileRepository profiles,
    IGstReturnPeriodRepository returnPeriods,
    IUserRepository users,
    IBusinessClock clock)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<GstFilingProfileDto>> HandleAsync(
        DeclareGstFilingProfileCommand command,
        CancellationToken ct)
    {
        if (command.ShopId != command.ActiveShopId || command.Session?.ActiveShopId != command.ShopId)
        {
            return Errors.Shop.MembershipNotFound;
        }

        return await access.WriteAsync(
            command.Session,
            command.UserId,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            (shop, lease, token) => WriteAsync(shop, command, lease, token),
            ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<GstFilingProfileDto>> WriteAsync(
        Shop shop,
        DeclareGstFilingProfileCommand command,
        ShopLicenceLease lease,
        CancellationToken ct)
    {
        if (ShopSetupAccess.Denial(lease.CurrentDecision(), allowSetup: true) is { } denial)
        {
            return denial;
        }

        var now = clock.UtcNow;
        // Keep the first response identical to the timestamp persisted by PostgreSQL.
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
        var today = clock.GetBusinessDate(now, shop.BusinessTimeZoneId);

        var revisions = await profiles.ListAsync(shop.Id, ct);
        var history = new GstFilingProfileHistory(revisions);
        if (command.ExpectedRevision != history.LatestRevision)
        {
            return Errors.GstFilingProfile.RevisionConflict;
        }

        if (await CoversLockedReturnAsync(shop.Id, command, ct))
        {
            return Errors.GstFilingProfile.EffectiveFromCoversLockedReturn;
        }

        var registrationResult = shop.DeclareGstRegistrationDate(command.RegistrationDate, today);
        if (registrationResult.IsError)
        {
            return registrationResult.Errors;
        }

        var declaration = new GstFilingDeclaration(
            command.EffectiveFrom,
            command.FilingFrequency,
            command.TurnoverBand,
            command.Reason);
        var declared = history.Declare(
            shop.Id,
            declaration,
            shop.TaxRegime,
            shop.GstRegistrationDate,
            today,
            command.UserId,
            now);
        if (declared.IsError)
        {
            return declared.Errors;
        }

        profiles.Add(declared.Value);
        var updatedHistory = new GstFilingProfileHistory([.. revisions, declared.Value]);
        var actorIds = updatedHistory.Revisions
            .Select(revision => revision.DeclaredByUserId)
            .Distinct()
            .ToArray();
        var displayNames = await users.GetDisplayNamesAsync(shop.Id, actorIds, ct);

        return GstFilingProfileMapper.ToDto(shop, updatedHistory, today, displayNames);
    }

    /// <summary>
    /// A revision re-maps every return period from its start, and a quarterly one from its quarter's start,
    /// so it may not reach back into a return whose figures are already prepared or filed.
    /// </summary>
    private async Task<bool> CoversLockedReturnAsync(Guid shopId, DeclareGstFilingProfileCommand command, CancellationToken ct)
    {
        var lockedThrough = await returnPeriods.GetLatestLockedPeriodEndAsync(shopId, ct);
        if (lockedThrough is not { } lastLockedDay)
        {
            return false;
        }

        var affectedFrom = command.FilingFrequency == GstFilingFrequency.Quarterly
            ? GstReturnPeriodRules.QuarterStartOf(command.EffectiveFrom)
            : command.EffectiveFrom;
        return affectedFrom <= lastLockedDay;
    }
}
