using Intelibill.Application.Features.GstReturns.Gstr2b.Services;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class Gstr2bImportTests
{
    [Fact]
    public async Task RecheckingShopRegistration_DoesNotUseTrackedOldGstin()
    {
        using var shop = await OpenShopAsync();
        await using var request = _factory.Services.CreateAsyncScope();
        var access = request.ServiceProvider.GetRequiredService<Gstr2bAccess>();
        var first = await access.ReadShopAsync(shop.ShopId, CancellationToken.None);
        Assert.False(first.IsError);

        var changed = TestTaxProfile.NewGstin();
        await using (var separate = _factory.Services.CreateAsyncScope())
        {
            var db = separate.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var entity = await db.Shops.SingleAsync(row => row.Id == shop.ShopId);
            db.Entry(entity).Property(row => row.GstNumber).CurrentValue = changed;
            await db.SaveChangesAsync();
        }

        var current = await access.ReadShopAsync(shop.ShopId, CancellationToken.None);
        Assert.False(current.IsError);
        Assert.Equal(changed, current.Value.Gstin);
    }
}
