using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.Setup;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Exports.Tally;

public sealed record GetTallyProfileQuery(Guid ShopId, Guid Actor, Guid? ActiveShopId);

public sealed record UpdateTallyProfileCommand(Guid ShopId, Guid Actor, SessionClaims? Session, TallyProfileUpdate Update);

public sealed record SetTallyLedgerMappingsCommand(Guid ShopId, Guid Actor, SessionClaims? Session, TallyLedgerMappingsUpdate Update);

public sealed class GetTallyProfileQueryHandler(
    TallyExportAccess access,
    IShopTallySettingsRepository settings,
    ITallyProfileStore store)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<TallyProfileDto>> HandleAsync(GetTallyProfileQuery query, CancellationToken ct)
    {
        if (query.ShopId != query.ActiveShopId)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (await access.ReadDenialAsync(query.Actor, query.ShopId, ct) is { } denial)
        {
            return denial;
        }

        var profile = await settings.GetAsync(query.ShopId, ct) ?? ShopTallySettings.Create(query.ShopId);
        var mappings = await store.GetMappingsAsync(query.ShopId, ct);
        return TallyProfileProjection.Project(profile, mappings);
    }
#pragma warning restore CA1062
}

public sealed class UpdateTallyProfileCommandHandler(
    ShopSetupAccess access,
    IShopTallySettingsRepository settings,
    ITallyProfileStore store,
    TimeProvider clock)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<TallyProfileDto>> HandleAsync(UpdateTallyProfileCommand command, CancellationToken ct)
    {
        if (command.Session?.ActiveShopId != command.ShopId)
        {
            return Errors.Shop.MembershipNotFound;
        }

        var validation = TallyProfileRules.Validate(command.Update);
        if (validation.IsError)
        {
            return validation.Errors;
        }

        return await access.WriteAsync(
            command.Session,
            command.Actor,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            (_, _, token) => UpdateAsync(command, token),
            ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<TallyProfileDto>> UpdateAsync(UpdateTallyProfileCommand command, CancellationToken ct)
    {
        var saved = await settings.GetAsync(command.ShopId, ct);
        var profile = saved ?? ShopTallySettings.Create(command.ShopId);
        var update = command.Update;
        if (profile.Version != update.Version)
        {
            return Errors.TallyExport.ProfileVersionConflict;
        }

        var resolved = TallyProfileRules.ResolveVoucherTypes(update.VoucherTypeNames);
        var stored = JsonSerializer.Deserialize<Dictionary<string, string>>(profile.VoucherTypesJson);
        var existing = TallyProfileRules.ResolveVoucherTypes(stored);
        var voucherTypes = resolved.SequenceEqual(existing) ? profile.VoucherTypesJson : JsonSerializer.Serialize(resolved);
        var values = new ShopTallyProfileValues(
            update.CompanyName?.Trim() ?? "",
            update.InvoiceMode,
            update.WalkInHandling,
            update.SalesLedgerMode,
            update.DefaultGodownName.Trim(),
            voucherTypes);

        if (profile.ChangeExportProfile(values, command.Actor, clock.GetUtcNow()) && saved is null)
        {
            settings.Add(profile);
        }

        return TallyProfileProjection.Project(profile, await store.GetMappingsAsync(command.ShopId, ct));
    }
}

public sealed class SetTallyLedgerMappingsCommandHandler(
    ShopSetupAccess access,
    IShopTallySettingsRepository settings,
    ITallyProfileStore store,
    TimeProvider clock)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<TallyProfileDto>> HandleAsync(SetTallyLedgerMappingsCommand command, CancellationToken ct)
    {
        if (command.Session?.ActiveShopId != command.ShopId)
        {
            return Errors.Shop.MembershipNotFound;
        }

        var mappings = TallyProfileRules.NormalizeMappings(command.Update.Mappings);
        if (mappings.IsError)
        {
            return mappings.Errors;
        }

        return await access.WriteAsync(
            command.Session,
            command.Actor,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            (_, _, token) => UpdateAsync(command, mappings.Value, token),
            ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<TallyProfileDto>> UpdateAsync(
        SetTallyLedgerMappingsCommand command,
        IReadOnlyList<TallyLedgerMappingDto> mappings,
        CancellationToken ct)
    {
        var settingsEntity = await settings.GetAsync(command.ShopId, ct);
        if (settingsEntity?.CompanyName is null)
        {
            return Errors.TallyExport.ProfileMissing;
        }

        if (settingsEntity.Version != command.Update.Version)
        {
            return Errors.TallyExport.ProfileVersionConflict;
        }

        if (await store.FindPartyNameCollisionAsync(command.ShopId, mappings, ct) is { } name)
        {
            return Errors.TallyExport.LedgerNameDuplicate(name);
        }

        var saved = await store.GetMappingsAsync(command.ShopId, ct);
        var before = TallyProfileProjection.Project(settingsEntity, saved);
        if (!before.Mappings.SequenceEqual(mappings))
        {
            store.ReplaceMappings(command.ShopId, saved, mappings);
            settingsEntity.MarkUpdated(command.Actor, clock.GetUtcNow());
        }

        return before with { Mappings = mappings, Version = settingsEntity.Version };
    }
}
