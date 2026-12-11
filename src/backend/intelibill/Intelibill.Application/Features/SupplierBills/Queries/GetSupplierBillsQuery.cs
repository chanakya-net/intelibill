using System.Globalization;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.SupplierBills.Services;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.SupplierBills.Queries;

public sealed record GetSupplierBillsQuery(Guid Actor, Guid Shop, SupplierBillListRequest Request);

public sealed class GetSupplierBillsQueryHandler(IShopRepository shops, ISupplierBillRepository bills)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<SupplierBillPageDto>> HandleAsync(GetSupplierBillsQuery query, CancellationToken ct)
    {
        if (await shops.VerifyAsync(query.Actor, query.Shop, ct) is { } denied)
        {
            return denied;
        }

        var filter = ParseFilter(query.Request);
        if (filter.IsError)
        {
            return filter.Errors;
        }

        var page = await bills.GetPageAsync(query.Shop, filter.Value, ct);
        var items = page.Take(query.Request.PageSize).Select(bill => new SupplierBillSummaryDto(bill)).ToArray();
        var nextCursor = page.Count > items.Length
            ? string.Create(CultureInfo.InvariantCulture, $"{items[^1].BookingDate:yyyy-MM-dd}.{items[^1].Id:N}")
            : null;
        return new SupplierBillPageDto(items, nextCursor);
    }
#pragma warning restore CA1062

    private static ErrorOr<SupplierBillListFilter> ParseFilter(SupplierBillListRequest request)
    {
        if (request.PageSize is < 1 or > 100 || request.FromDate > request.ToDate
            || (request.Status is { } status && !Enum.IsDefined(status))
            || (request.DocumentType is { } type && !Enum.IsDefined(type)))
        {
            return Errors.SupplierBill.ListInvalid;
        }

        DateOnly? afterDate = null;
        Guid? afterId = null;
        if (request.Cursor is { Length: > 0 } cursor)
        {
            if (cursor.Length != 43 || cursor[10] != '.'
                || !DateOnly.TryParseExact(
                    cursor.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !Guid.TryParseExact(cursor.AsSpan(11), "N", out var id))
            {
                return Errors.SupplierBill.ListInvalid;
            }

            afterDate = date;
            afterId = id;
        }

        return new SupplierBillListFilter(
            request.SupplierId, request.Status, request.FromDate, request.ToDate, request.DocumentType, afterDate, afterId,
            request.PageSize + 1);
    }
}
