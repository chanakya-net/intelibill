namespace Intelibill.Application.Features.Exports.Accounting;

public enum AccountingBillKind
{
    NewReference = 1,
    AgainstReference = 2,
    OnAccount = 3,
}

public sealed record AccountingBillAllocation(string Name, AccountingBillKind Kind, decimal? Amount = null);
