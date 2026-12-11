using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Expenses.DTOs;
using Intelibill.Application.Features.SupplierReturns.DTOs;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.SupplierReturns.Services;

public sealed class SupplierReturnHistoryReader(SupplierReturnAccess access, ISupplierReturnRepository returns)
{
#pragma warning disable CA1062 // An explicit null guard on request would change exception behavior.
    public async Task<ErrorOr<IReadOnlyList<SupplierReturnDetailDto>>> ListAsync(
        Guid actor,
        Guid shopId,
        SupplierReturnHistoryRequest request,
        CancellationToken cancellationToken)
    {
        var filter = await AuthorizeFilterAsync(actor, shopId, request, cancellationToken);
        if (filter.IsError)
        {
            return filter.Errors;
        }

        var items = await ReadAsync(shopId, filter.Value, request.Page, request.PageSize, cancellationToken);
        return ErrorOrFactory.From(items);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on request would change exception behavior.
    public async Task<ErrorOr<PaginatedList<SupplierReturnDetailDto>>> PageAsync(
        Guid actor,
        Guid shopId,
        SupplierReturnHistoryRequest request,
        CancellationToken cancellationToken)
    {
        var filter = await AuthorizeFilterAsync(actor, shopId, request, cancellationToken);
        if (filter.IsError)
        {
            return filter.Errors;
        }

        var total = await returns.CountAsync(shopId, filter.Value, cancellationToken);
        var lastPage = Math.Max(1, (int)Math.Ceiling((decimal)total / request.PageSize));
        var page = Math.Min(request.Page, lastPage);
        var items = await ReadAsync(shopId, filter.Value, page, request.PageSize, cancellationToken);
        return new PaginatedList<SupplierReturnDetailDto>(items, total, page, request.PageSize);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<SupplierReturnHistoryFilter>> AuthorizeFilterAsync(
        Guid actor,
        Guid shopId,
        SupplierReturnHistoryRequest request,
        CancellationToken cancellationToken)
    {
        var auth = await access.AuthorizeAsync(actor, shopId, false, cancellationToken);
        if (auth.IsError)
        {
            return auth.Errors;
        }

        if (request.Page < 1 || request.PageSize is < 1 or > 100 || (request.Page - 1L) * request.PageSize > int.MaxValue)
        {
            return Errors.SupplierReturn.PagingInvalid;
        }

        SupplierReturnStatus? status = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!Enum.TryParse<SupplierReturnStatus>(request.Status, out var parsed))
            {
                return Errors.SupplierReturn.PagingInvalid;
            }

            status = parsed;
        }

        return new SupplierReturnHistoryFilter(request.SupplierId, request.ReceiptValueId, status, request.Search?.Trim());
    }

    private async Task<IReadOnlyList<SupplierReturnDetailDto>> ReadAsync(
        Guid shopId,
        SupplierReturnHistoryFilter filter,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var rows = await returns.ListAsync(shopId, filter, page, pageSize, cancellationToken);
        return rows.Select(PurchaseReceiptDetailReader.Map).ToArray();
    }
}
