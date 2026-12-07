using Intelibill.Application.Features.Expenses;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Expenses;

internal static class ExpenseGstTestDoubles
{
    internal static ExpenseGstStager CreateStager() =>
        new(
            Substitute.For<IShopRepository>(),
            Substitute.For<ISupplierRepository>(),
            Substitute.For<IExpenseGstRepository>(),
            Substitute.For<IGstInwardLineRepository>());
}
