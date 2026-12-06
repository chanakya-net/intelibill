namespace Intelibill.Application.Features.Exports.Accounting;

public enum AccountingBillKind
{
    NewReference = 1,
    AgainstReference = 2,
}

public sealed record AccountingBillAllocation(string Name, AccountingBillKind Kind);
