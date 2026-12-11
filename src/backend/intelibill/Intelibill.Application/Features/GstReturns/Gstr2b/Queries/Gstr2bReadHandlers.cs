using ErrorOr;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;
using Intelibill.Domain.Common;
using Intelibill.Domain.Interfaces.Repositories;
using Gstr2bErrors = Intelibill.Application.Common.Errors.Errors.Gstr2b;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Queries;

public sealed class GetGstr2bImportsQueryHandler(Gstr2bReadService reader, IGstr2bRepository repository)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<Gstr2bImportDto[]>> HandleAsync(GetGstr2bImportsQuery query, CancellationToken ct)
    {
        var shop = await reader.AuthorizeAsync(query.ShopId, query.Actor, ct);
        if (shop.IsError)
        {
            return shop.Errors;
        }

        var versions = await repository.ListVersionsAsync(shop.Value.Period(query.Period), 200, ct);
        return versions.Select(version => Gstr2bImportDto.From(version, query.Period)).ToArray();
    }
#pragma warning restore CA1062
}

public sealed class GetGstr2bSummaryQueryHandler(Gstr2bReadService reader, IGstReturnReadStore snapshots)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<Gstr2bSummaryDto>> HandleAsync(GetGstr2bSummaryQuery query, CancellationToken ct)
    {
        await using var snapshot = await snapshots.OpenSnapshotAsync(ct);
        var shop = await reader.AuthorizeAsync(query.ShopId, query.Actor, ct);
        if (shop.IsError)
        {
            return shop.Errors;
        }

        var report = await reader.ReadReportAsync(shop.Value, query.Period, ct);
        return report.IsError ? report.Errors : report.Value.Summary;
    }
#pragma warning restore CA1062
}

public sealed class GetGstr2bMatchesQueryHandler(
    Gstr2bReadService reader, IGstr2bRepository repository, IGstReturnReadStore snapshots)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<Gstr2bPageDto<Gstr2bMatchDto>>> HandleAsync(GetGstr2bMatchesQuery query, CancellationToken ct)
    {
        if (!Gstr2bPaging.Valid(query.Page, query.PageSize) || query.Outcome.HasValue && !Enum.IsDefined(query.Outcome.Value))
        {
            return Gstr2bErrors.ReadFilterInvalid;
        }

        await using var snapshot = await snapshots.OpenSnapshotAsync(ct);
        var shop = await reader.AuthorizeAsync(query.ShopId, query.Actor, ct);
        if (shop.IsError)
        {
            return shop.Errors;
        }

        var key = shop.Value.Period(query.Period);
        var current = await repository.GetCurrentAsync(key, ct);
        if (current is null)
        {
            return new Gstr2bPageDto<Gstr2bMatchDto>([], 0, query.Page, query.PageSize);
        }

        var matches = await repository.ListMatchesAsync(
            key, current.Id, query.Outcome, null, Gstr2bPaging.Offset(query.Page, query.PageSize), query.PageSize, ct);
        var items = await reader.ReadMatchesAsync(key, current.Id, matches.Items, ct);
        return new Gstr2bPageDto<Gstr2bMatchDto>(items, matches.Total, query.Page, query.PageSize);
    }
#pragma warning restore CA1062
}

public sealed class GetGstr2bCasesQueryHandler(
    Gstr2bReadService reader, IGstr2bRepository repository, IGstReturnReadStore snapshots)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<Gstr2bPageDto<Gstr2bCaseDto>>> HandleAsync(GetGstr2bCasesQuery query, CancellationToken ct)
    {
        var supplier = Gstin.Normalize(query.SupplierGstin);
        if (!Gstr2bPaging.Valid(query.Page, query.PageSize)
            || (query.Status.HasValue && !Enum.IsDefined(query.Status.Value))
            || (query.Outcome.HasValue && !Enum.IsDefined(query.Outcome.Value))
            || (supplier is not null && !Gstin.IsValid(supplier)))
        {
            return Gstr2bErrors.ReadFilterInvalid;
        }

        await using var snapshot = await snapshots.OpenSnapshotAsync(ct);
        var shop = await reader.AuthorizeAsync(query.ShopId, query.Actor, ct);
        if (shop.IsError)
        {
            return shop.Errors;
        }

        var key = shop.Value.Period(query.Period);
        var page = await repository.ListCasesAsync(key, query.Status, query.Outcome, supplier,
            Gstr2bPaging.Offset(query.Page, query.PageSize), query.PageSize, ct);
        return new Gstr2bPageDto<Gstr2bCaseDto>(page.Items.Select(Gstr2bCaseDto.From).ToArray(), page.Total, query.Page, query.PageSize);
    }
#pragma warning restore CA1062
}

public sealed class GetGstr2bCaseQueryHandler(
    Gstr2bReadService reader, IGstr2bRepository repository, IGstReturnReadStore snapshots)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<Gstr2bCaseDto>> HandleAsync(GetGstr2bCaseQuery query, CancellationToken ct)
    {
        await using var snapshot = await snapshots.OpenSnapshotAsync(ct);
        var shop = await reader.AuthorizeAsync(query.ShopId, query.Actor, ct);
        if (shop.IsError)
        {
            return shop.Errors;
        }

        var key = await repository.GetCasePeriodAsync(query.ShopId, shop.Value.Gstin, query.CaseId, ct);
        if (key is null)
        {
            return Gstr2bErrors.CaseNotFound;
        }

        var item = await repository.GetCaseAsync(key, query.CaseId, ct);
        if (item is null)
        {
            return Gstr2bErrors.CaseNotFound;
        }

        var imported = await repository.GetCurrentAsync(key, ct);
        if (imported is null)
        {
            return Gstr2bErrors.NotImported;
        }

        return await reader.ReadCaseAsync(shop.Value, item, imported, ct);
    }
#pragma warning restore CA1062
}

internal static class Gstr2bPaging
{
    public static bool Valid(int page, int pageSize) => page is >= 1 and <= 40_000 && pageSize is >= 1 and <= 100;

    public static int Offset(int page, int pageSize) => (page - 1) * pageSize;
}
