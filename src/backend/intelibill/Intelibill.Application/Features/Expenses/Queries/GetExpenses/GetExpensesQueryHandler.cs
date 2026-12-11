using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Features.Expenses.DTOs;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Expenses.Queries.GetExpenses;

public sealed class GetExpensesQueryHandler(IExpenseRepository expenseRepository)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<PaginatedList<ExpenseListItemDto>>> Handle(
        GetExpensesQuery query,
        CancellationToken cancellationToken)
    {
        var (items, totalCount) = await expenseRepository.GetPagedByShopAsync(
            query.ShopId,
            query.SearchTerm,
            GetExpensesQueryValidator.ParseStatus(query.Status),
            query.PageNumber,
            query.PageSize,
            cancellationToken);

        var dtos = items.Select(e => new ExpenseListItemDto(
            e.Id,
            e.Amount,
            e.Category.Name,
            e.PaidTo,
            e.ExpenseDate,
            e.IsVoided, e.Treatment)).ToList();

        return new PaginatedList<ExpenseListItemDto>(dtos, totalCount, query.PageNumber, query.PageSize);
    }
#pragma warning restore CA1062
}
