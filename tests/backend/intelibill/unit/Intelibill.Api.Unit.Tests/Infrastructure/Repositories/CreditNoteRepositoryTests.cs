using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Repositories;

public sealed partial class CreditNoteRepositoryTests
{
    private static async Task<ApplicationDbContext> CreateContextAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var context = new ApplicationDbContext(options);
        await context.Database.EnsureCreatedAsync();
        return context;
    }

    private static CreditNote CreateCreditNote(
        Guid shopId,
        Guid saleReturnId,
        string code = "CN-001",
        Guid? linkedCustomerId = null)
    {
        var result = CreditNote.Issue(
            shopId,
            saleReturnId,
            100m,
            "Test reason",
            code,
            null,
            linkedCustomerId: linkedCustomerId);
        return result.Value;
    }

    private static async Task<(Sale sale, SaleReturn saleReturn)> SeedSaleAndReturnAsync(
        ApplicationDbContext context,
        Guid shopId,
        string invoiceNumber = "INV-001",
        string returnNumber = "RET-001",
        string? customerName = null)
    {
        var sale = TestSales.Create(
            shopId, invoiceNumber, null, customerName, null,
            PaymentMethod.Cash, DateTimeOffset.UtcNow, 100m, 0m, 100m, 0m, []);
        await context.Sales.AddAsync(sale);

        var saleReturn = SaleReturn.Record(
            shopId, sale.Id, returnNumber,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow), Guid.NewGuid(), null,
            0m, 0m, 0m, null, 0m, 0m, null, null, []).Value;
        await context.SaleReturns.AddAsync(saleReturn);

        await context.SaveChangesAsync();
        return (sale, saleReturn);
    }
}
