using Intelibill.Domain.Entities;

namespace Intelibill.Domain.Interfaces.Repositories;

public interface IExpenseGstRepository
{
    Task<ExpenseGstDetail?> GetAsync(Guid shopId, Guid expenseId, CancellationToken ct);
    Task<GstInwardLine?> GetOriginalInwardLineAsync(Guid shopId, Guid expenseId, CancellationToken ct);
    Task AddAsync(ExpenseGstDetail detail, CancellationToken ct);
}
