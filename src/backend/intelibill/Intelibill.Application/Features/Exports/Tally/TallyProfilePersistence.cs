using System.Text.Json;
using Intelibill.Domain.Entities;

namespace Intelibill.Application.Features.Exports.Tally;

public interface ITallyProfileStore
{
    Task<IReadOnlyList<TallyLedgerMapping>> GetMappingsAsync(Guid shopId, CancellationToken ct);
    void ReplaceMappings(Guid shopId, IReadOnlyList<TallyLedgerMapping> saved, IReadOnlyList<TallyLedgerMappingDto> requested);
    Task<string?> FindPartyNameCollisionAsync(Guid shopId, IReadOnlyList<TallyLedgerMappingDto> mappings, CancellationToken ct);
}

public static class TallyProfileProjection
{
#pragma warning disable CA1062 // An explicit null guard on settings would change exception behavior.
    public static TallyProfileDto Project(ShopTallySettings settings, IReadOnlyList<TallyLedgerMapping> mappings) =>
        new(
            settings.CompanyName,
            settings.InvoiceMode,
            settings.WalkInHandling,
            settings.SalesLedgerMode,
            settings.DefaultGodownName,
            TallyProfileRules.ResolveVoucherTypes(JsonSerializer.Deserialize<Dictionary<string, string>>(settings.VoucherTypesJson)),
            settings.Version,
            mappings.Select(mapping => new TallyLedgerMappingDto(mapping.Role, mapping.Qualifier, mapping.LedgerName, mapping.ParentGroup))
                .ToList());
#pragma warning restore CA1062
}
