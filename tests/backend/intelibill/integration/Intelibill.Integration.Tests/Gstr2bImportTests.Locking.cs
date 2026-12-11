using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class Gstr2bImportTests
{
    [Fact]
    public async Task CaseLockLoadsOnlyTheRequestedPageAndLeavesTheFollowingRowUnlocked()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        await ImportAsync(shop, MultiDocumentStatement(gstin, TestTaxProfile.NewGstin()), Guid.NewGuid());
        var key = new Gstr2bPeriodKey(shop.ShopId, gstin, new GstReturnMonth(202610));
        await using var firstScope = _factory.Services.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var firstTransaction = await first.Database.BeginTransactionAsync();
        await firstScope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId, CancellationToken.None);
        var expected = await first.Gstr2bMatchCases.AsNoTracking()
            .Where(row => row.ShopId == shop.ShopId && row.RecipientGstin == gstin && row.ReturnPeriodValue == key.ReturnPeriod.Value)
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync();
        Assert.True(expected.Length > 2);

        var repository = firstScope.ServiceProvider.GetRequiredService<IGstr2bRepository>();
        var locked = await repository.ListCasesForUpdateAsync(key, 2, CancellationToken.None);

        Assert.Equal(expected.Take(2), locked.Select(row => row.Id));
        await using var secondScope = _factory.Services.CreateAsyncScope();
        var second = secondScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var secondTransaction = await second.Database.BeginTransactionAsync();
        await secondScope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shop.ShopId, CancellationToken.None);
        var nextId = expected[2];
        var next = await second.Gstr2bMatchCases.Where(row => row.ShopId == shop.ShopId && row.Id == nextId)
            .ForUpdateSkipLocked()
            .Select(row => row.Id)
            .SingleOrDefaultAsync();
        Assert.Equal(nextId, next);
        var firstId = expected[0];
        var unavailable = await second.Gstr2bMatchCases.Where(row => row.ShopId == shop.ShopId && row.Id == firstId)
            .ForUpdateSkipLocked()
            .Select(row => row.Id)
            .ToArrayAsync();
        Assert.Empty(unavailable);
    }
}
