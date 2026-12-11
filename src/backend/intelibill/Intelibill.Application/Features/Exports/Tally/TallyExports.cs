using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Exports.Sales.Queries.ExportSales;

namespace Intelibill.Application.Features.Exports.Tally;

public interface ITallyExports
{
    Task<ErrorOr<TallyExportFile>> ExportAsync(TallyExportRequest request, CancellationToken ct);
    Task<ErrorOr<TallyExportHistory>> HistoryAsync(Guid shopId, string? cursor, int pageSize, CancellationToken ct);
    Task<ErrorOr<TallyExportFile>> FileAsync(Guid shopId, Guid batchId, CancellationToken ct);
}

public sealed record TallyExportRequest(
    Guid ShopId, Guid Actor, DateOnly From, DateOnly To, TallyExportScope Scope, TallyExportMode Mode, Guid? BatchId);

public sealed record ExportTallyQuery(Guid ShopId, Guid Actor, TallyExportSelection Selection);
public sealed record CreateTallyExportBatchCommand(Guid ShopId, Guid Actor, TallyExportSelection Selection);
public sealed record GetTallyExportBatchesQuery(Guid ShopId, Guid Actor, string? Cursor, int PageSize);
public sealed record GetTallyExportBatchFileQuery(Guid ShopId, Guid Actor, Guid BatchId);
public sealed record ExportTallyOpeningBalancesQuery(Guid ShopId, Guid Actor, DateOnly AsOf);

public sealed class ExportTallyQueryHandler(TallyExportAccess access, ITallyExports exports)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<TallyExportFile>> HandleAsync(ExportTallyQuery query, CancellationToken ct)
    {
        if (await access.ReadDenialAsync(query.Actor, query.ShopId, ct) is { } denial)
        {
            return denial;
        }
        var selection = query.Selection with { Mode = nameof(TallyExportMode.Full) };
        var request = TallyExportRequestRules.Parse(query.ShopId, query.Actor, selection, null);
        return request.IsError ? request.Errors : await exports.ExportAsync(request.Value, ct);
    }
#pragma warning restore CA1062
}

public sealed class CreateTallyExportBatchCommandHandler(TallyExportAccess access, ITallyExports exports)
{
#pragma warning disable CA1062 // An explicit null guard on command would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<TallyExportFile>> HandleAsync(CreateTallyExportBatchCommand command, CancellationToken ct)
    {
        if (await access.ReadDenialAsync(command.Actor, command.ShopId, ct) is { } denial)
        {
            return denial;
        }
        var request = TallyExportRequestRules.Parse(command.ShopId, command.Actor, command.Selection, Guid.CreateVersion7());
        return request.IsError ? request.Errors : await exports.ExportAsync(request.Value, ct);
    }
#pragma warning restore CA1062
}

public sealed class GetTallyExportBatchesQueryHandler(TallyExportAccess access, ITallyExports exports)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<TallyExportHistory>> HandleAsync(GetTallyExportBatchesQuery query, CancellationToken ct)
    {
        if (await access.ReadDenialAsync(query.Actor, query.ShopId, ct) is { } denial)
        {
            return denial;
        }

        return query.PageSize is >= 1 and <= 100
            ? await exports.HistoryAsync(query.ShopId, query.Cursor, query.PageSize, ct)
            : Errors.TallyExport.SelectionInvalid;
    }
#pragma warning restore CA1062
}

public sealed class GetTallyExportBatchFileQueryHandler(TallyExportAccess access, ITallyExports exports)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<TallyExportFile>> HandleAsync(GetTallyExportBatchFileQuery query, CancellationToken ct)
    {
        if (await access.ReadDenialAsync(query.Actor, query.ShopId, ct) is { } denial)
        {
            return denial;
        }

        return await exports.FileAsync(query.ShopId, query.BatchId, ct);
    }
#pragma warning restore CA1062
}

public sealed class ExportTallyOpeningBalancesQueryHandler(TallyExportAccess access, ITallyExports exports)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<TallyExportFile>> HandleAsync(ExportTallyOpeningBalancesQuery query, CancellationToken ct)
    {
        if (await access.ReadDenialAsync(query.Actor, query.ShopId, ct) is { } denial)
        {
            return denial;
        }

        if (query.AsOf == DateOnly.MinValue || query.AsOf == DateOnly.MaxValue)
        {
            return Errors.TallyExport.SelectionInvalid;
        }

        return await exports.ExportAsync(new TallyExportRequest(
            query.ShopId, query.Actor, query.AsOf, query.AsOf, TallyExportScope.OpeningBalances,
            TallyExportMode.Full, Guid.CreateVersion7()), ct);
    }
#pragma warning restore CA1062
}

internal static class TallyExportRequestRules
{
    internal static ErrorOr<TallyExportRequest> Parse(Guid shopId, Guid actor, TallyExportSelection selection, Guid? batchId)
    {
        if (selection.From == DateOnly.MinValue || selection.To == DateOnly.MaxValue)
        {
            return Errors.TallyExport.SelectionInvalid;
        }

        if (SalesExportRange.Validate(selection.From, selection.To) is { } invalidRange)
        {
            return invalidRange;
        }

        if (!TryParse(selection.Scope, out TallyExportScope scope)
            || scope == TallyExportScope.OpeningBalances
            || !TryParse(selection.Mode, out TallyExportMode mode))
        {
            return Errors.TallyExport.SelectionInvalid;
        }

        return new TallyExportRequest(shopId, actor, selection.From, selection.To, scope, mode, batchId);
    }

    private static bool TryParse<T>(string value, out T parsed) where T : struct, Enum =>
        Enum.TryParse(value, ignoreCase: true, out parsed)
        && string.Equals(parsed.ToString(), value, StringComparison.OrdinalIgnoreCase);
}
