using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record ExpenseCorrectedDomainEvent(
    Guid ShopId,
    Guid ExpenseId,
    Guid OriginalExpenseId,
    Guid CategoryId,
    decimal Amount,
    DateOnly ExpenseDate,
    ExpenseTreatment Treatment) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}
